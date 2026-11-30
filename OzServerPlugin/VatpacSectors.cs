using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using vatsys;

namespace OzServerPlugin;

// Switches off VatpacPlugin's own sector handling for the session, so that OzServer is the only
// thing deciding which sectors vatSys lists as controlled.
//
// VatpacPlugin (badvectors/VatpacPlugin, Sectors.cs) drives MMI.SectorsControlled from the VSCS
// panel by itself. Sectors.Init grants the logon position's group when the network connects, and
// Sectors.CheckActive - run on every VSCS change, frequency error and primary frequency change -
// takes out any controlled sector whose line is on the panel without transmitting. That is where a
// held sector kept leaving vatSys, with the tags inside it: about three seconds into every APP
// logon, when vatSys loads the terminal area's lines idle, and again on every Transmit press
// (SY_APP on 30 Nov 2026, BN_APP the day before). The tracker put each one back
// (RestoreOwnedToMmi), but only after vatSys had let its tags go.
//
// AfvSectorClaimer already does both jobs - it was adapted from that file - so nothing is lost by
// stopping them. What stops is only the calls into VatpacPlugin's Sectors class. Its handlers do
// other things as well (the "Extending ..." controller-info line, its simulator), so each handler
// is replaced by one that runs everything the original runs except those calls, in the same
// order. The replacement is built from the handler's own IL rather than from knowledge of one
// VatpacPlugin version: a handler that is not a plain run of static calls (optionally ending early
// on a static bool) is left exactly as it is, and Quiet then reads false so that the rest of the
// plugin keeps working around the sweep as it did before.
//
// Undone when OzServer is disabled for the session: plain vatSys then gets VatpacPlugin back whole.
static class VatpacSectors
{
    const string VatpacAssembly = "VatpacPlugin";
    const string SectorsType = "VatpacPlugin.Sectors";
    const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    // vatSys builds its plugins one after another, and VatpacPlugin subscribes in its constructor -
    // possibly after this plugin's. So the handlers are looked for again for a while after
    // startup, on every connect, and whenever Quiet is read.
    static readonly TimeSpan RecheckEvery = TimeSpan.FromSeconds(2);
    const int Rechecks = 15;

    sealed class Replaced
    {
        public EventInfo Event = null!;
        public Delegate Original = null!;
        public Delegate Replacement = null!;
    }

    static readonly object Gate = new();
    static readonly List<Replaced> _replaced = new();
    // Handlers that call into Sectors but could not be replaced, so each is logged once.
    static readonly HashSet<string> _leftAlone = new(StringComparer.Ordinal);
    static System.Threading.Timer? _recheck;
    static int _rechecksLeft;

    public static void Initialise()
    {
        OzServerMode.DisabledChanged += (_, _) => Restore();
        Network.Connected += (_, _) => Apply();

        Apply();
        _rechecksLeft = Rechecks;
        _recheck = new System.Threading.Timer(_ =>
        {
            Apply();
            if (--_rechecksLeft <= 0)
                _recheck?.Dispose();
        }, null, RecheckEvery, RecheckEvery);
    }

    // Whether nothing of VatpacPlugin's is left taking sectors out of vatSys: it is not installed,
    // or its sector handling has been switched off.
    public static bool Quiet => Apply();

    // Replaces every VatpacPlugin handler that calls into its Sectors class. Safe to call at any
    // time and from any thread; returns Quiet.
    public static bool Apply()
    {
        if (OzServerMode.Disabled)
            return false;

        try
        {
            lock (Gate)
                return ApplyLocked();
        }
        catch (Exception ex)
        {
            LogOnce("apply", $"Couldn't look for VatpacPlugin's sector handling: {ex.Message}");
            return false;
        }
    }

    static bool ApplyLocked()
    {
        if (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == VatpacAssembly))
            return true;

        var quiet = true;

        foreach (var evt in typeof(Audio).GetEvents(Statics).Concat(typeof(Network).GetEvents(Statics)))
        {
            // A field-like event keeps its handlers in a private field of the same name.
            var field = evt.DeclaringType?.GetField(evt.Name, Statics);
            if (field == null || !typeof(Delegate).IsAssignableFrom(field.FieldType))
                continue;

            if (field.GetValue(null) is not Delegate handlers)
                continue;

            foreach (var handler in handlers.GetInvocationList())
            {
                var method = handler.Method;
                if (method.DeclaringType?.Assembly.GetName().Name != VatpacAssembly)
                    continue;

                var steps = WithoutSectorCalls(method, out var callsSectors, out var dropped);
                if (!callsSectors)
                    continue;

                var name = $"{method.DeclaringType.Name}.{method.Name}";
                if (steps == null || !Replace(evt, handler, steps, name))
                {
                    quiet = false;
                    LogOnce(evt.Name + ":" + name,
                        $"VatpacPlugin's sector handling left running on {evt.DeclaringType?.Name}.{evt.Name} - {name} is not in a form this version can take it out of");
                    continue;
                }

                ActionLog.Log("Vatpac",
                    $"Switched off VatpacPlugin's sector handling on {evt.DeclaringType?.Name}.{evt.Name} - {string.Join(", ", dropped)} no longer runs"
                    + (steps.Count > 0 ? $"; still run: {string.Join(", ", steps.Select(s => s.Name))}" : ""),
                    new
                    {
                        action = "vatpac_sectors_off",
                        vatsys_event = $"{evt.DeclaringType?.Name}.{evt.Name}",
                        handler = name,
                        dropped,
                        kept = steps.Select(s => s.Name).ToArray(),
                        vatpac_version = method.DeclaringType.Assembly.GetName().Version?.ToString()
                    });
            }
        }

        return quiet;
    }

    static bool Replace(EventInfo evt, Delegate original, List<Step> steps, string name)
    {
        var add = evt.GetAddMethod(true);
        var remove = evt.GetRemoveMethod(true);
        if (add == null || remove == null || evt.EventHandlerType == null)
            return false;

        // Bound to whatever handler type the event has: Run takes (object, EventArgs), which every
        // EventHandler and EventHandler<T> accepts.
        Delegate replacement;
        try
        {
            replacement = Delegate.CreateDelegate(evt.EventHandlerType, new Runner(steps, name), typeof(Runner).GetMethod(nameof(Runner.Run))!);
        }
        catch (ArgumentException)
        {
            return false;
        }

        remove.Invoke(null, new object[] { original });
        add.Invoke(null, new object[] { replacement });
        _replaced.Add(new Replaced { Event = evt, Original = original, Replacement = replacement });
        return true;
    }

    // Puts VatpacPlugin's own handlers back, when OzServer is disabled for the session.
    static void Restore()
    {
        try
        {
            lock (Gate)
            {
                _recheck?.Dispose();

                foreach (var replaced in _replaced)
                {
                    replaced.Event.GetRemoveMethod(true)?.Invoke(null, new object[] { replaced.Replacement });
                    replaced.Event.GetAddMethod(true)?.Invoke(null, new object[] { replaced.Original });
                }

                if (_replaced.Count > 0)
                    ActionLog.Log("Vatpac", "Gave VatpacPlugin its sector handling back - OzServer is disabled",
                        new { action = "vatpac_sectors_restored", handlers = _replaced.Count });

                _replaced.Clear();
            }
        }
        catch (Exception ex)
        {
            LogOnce("restore", $"Couldn't give VatpacPlugin its sector handling back: {ex.Message}");
        }
    }

    static void LogOnce(string key, string message)
    {
        lock (_leftAlone)
        {
            if (!_leftAlone.Add(key))
                return;
        }

        ActionLog.Log("Vatpac", message, new { action = "vatpac_sectors_left_on", key });
    }

    // One thing a replacement handler does: a call, or a check that ends the handler early.
    sealed class Step
    {
        public string Name = "";
        public Action? Call;
        public Func<bool>? EndIf;
    }

    sealed class Runner
    {
        readonly List<Step> _steps;
        readonly string _name;

        public Runner(List<Step> steps, string name)
        {
            _steps = steps;
            _name = name;
        }

        // Contained: vatSys raises some of these events from inside its own VSCS click handling
        // and from an async void, where an exception ends the process.
        public void Run(object? sender, EventArgs e)
        {
            try
            {
                foreach (var step in _steps)
                {
                    if (step.EndIf != null)
                    {
                        if (step.EndIf())
                            return;
                    }
                    else
                    {
                        step.Call!();
                    }
                }
            }
            catch (Exception ex)
            {
                LogOnce("run:" + _name, $"VatpacPlugin's {_name} failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
    }

    // The handler as a list of steps with its calls into VatpacPlugin's Sectors class left out, or
    // null when it is not in the one form that can be rebuilt faithfully:
    //
    //   call  <static void, no arguments>            any number, in any order with the next
    //   call  <static bool, no arguments>
    //   brtrue / brfalse  <a ret, or past a ret>     ends the handler early
    //   ret                                          last
    //
    // which is what a handler of the shape "A(); B(); if (!C) D();" compiles to in a release build.
    // Anything else - arguments, locals, instance calls, a branch elsewhere - returns null.
    static List<Step>? WithoutSectorCalls(MethodBase method, out bool callsSectors, out string[] dropped)
    {
        callsSectors = false;
        dropped = Array.Empty<string>();

        var code = Disassemble(method);
        if (code == null)
            return null;

        var steps = new List<Step>();
        var left = new List<string>();
        var simple = true;

        for (var i = 0; i < code.Count; i++)
        {
            var instruction = code[i];

            if (instruction.Code == OpCodes.Call || instruction.Code == OpCodes.Callvirt)
            {
                MethodBase? target;
                try
                {
                    target = method.Module.ResolveMethod(instruction.Operand,
                        method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : null,
                        method.IsGenericMethod ? method.GetGenericArguments() : null);
                }
                catch (Exception)
                {
                    target = null;
                }

                var intoSectors = target?.DeclaringType?.FullName == SectorsType;
                if (intoSectors)
                    callsSectors = true;

                if (target is not MethodInfo { IsStatic: true } call || call.GetParameters().Length != 0 || call.IsGenericMethod)
                {
                    simple = false;
                    continue;
                }

                var name = $"{call.DeclaringType?.Name}.{call.Name}";

                if (call.ReturnType == typeof(void))
                {
                    if (intoSectors)
                        left.Add(name);
                    else
                        steps.Add(new Step { Name = name, Call = (Action)Delegate.CreateDelegate(typeof(Action), call) });
                    continue;
                }

                // A bool that decides whether the rest runs, and never one of Sectors' own. Either
                // the branch goes to a ret (taken: the handler ends), or it steps over a ret that
                // follows it directly (not taken: the handler ends).
                var branch = i + 1 < code.Count ? code[i + 1] : null;
                var onTrue = branch != null && (branch.Code == OpCodes.Brtrue || branch.Code == OpCodes.Brtrue_S);
                var onFalse = branch != null && (branch.Code == OpCodes.Brfalse || branch.Code == OpCodes.Brfalse_S);
                if (call.ReturnType != typeof(bool) || intoSectors || branch == null || !(onTrue || onFalse))
                {
                    simple = false;
                    continue;
                }

                var jumpsTo = branch.Next + branch.Operand;
                var check = (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), call);

                if (code.Any(c => c.Offset == jumpsTo && c.Code == OpCodes.Ret))
                {
                    // The instruction after the branch carries on; a ret there is the handler's last.
                    steps.Add(new Step { Name = (onTrue ? "unless " : "if ") + name, EndIf = onTrue ? check : () => !check() });
                    i += 1;
                    continue;
                }

                if (i + 3 < code.Count && code[i + 2].Code == OpCodes.Ret && code[i + 3].Offset == jumpsTo)
                {
                    steps.Add(new Step { Name = (onTrue ? "if " : "unless ") + name, EndIf = onTrue ? () => !check() : check });
                    i += 2;
                    continue;
                }

                simple = false;
                continue;
            }

            if (instruction.Code == OpCodes.Nop)
                continue;

            if (instruction.Code == OpCodes.Ret && i == code.Count - 1)
                continue;

            simple = false;
        }

        dropped = left.ToArray();
        return simple && callsSectors ? steps : null;
    }

    sealed class Instruction
    {
        public OpCode Code;
        public int Offset;
        // Where the instruction after this one starts: what a branch's operand is relative to.
        public int Next;
        public int Operand;
    }

    static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null)!)
        .ToDictionary(c => c.Value);

    static List<Instruction>? Disassemble(MethodBase method)
    {
        byte[]? il;
        try
        {
            il = method.GetMethodBody()?.GetILAsByteArray();
        }
        catch (Exception)
        {
            il = null;
        }

        if (il == null)
            return null;

        var code = new List<Instruction>();
        var at = 0;

        while (at < il.Length)
        {
            var offset = at;
            short value = il[at++];
            if (value == 0xFE)
            {
                if (at >= il.Length)
                    return null;
                value = unchecked((short)(0xFE00 | il[at++]));
            }

            if (!OpCodesByValue.TryGetValue(value, out var opCode))
                return null;

            int size;
            switch (opCode.OperandType)
            {
                case OperandType.InlineNone:
                    size = 0;
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    size = 1;
                    break;
                case OperandType.InlineVar:
                    size = 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    size = 8;
                    break;
                case OperandType.InlineSwitch:
                    if (at + 4 > il.Length)
                        return null;
                    size = 4 + 4 * BitConverter.ToInt32(il, at);
                    break;
                default:
                    size = 4;
                    break;
            }

            if (size < 0 || at + size > il.Length)
                return null;

            var operand = size == 1 ? (sbyte)il[at] : size == 4 ? BitConverter.ToInt32(il, at) : 0;
            at += size;
            code.Add(new Instruction { Code = opCode, Offset = offset, Next = at, Operand = operand });
        }

        return code;
    }
}
