using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace OzServerPlugin;

// OzServer's clock, as this PC can best tell it: for comparing with times the server has recorded,
// and for stamping the log lines sent to it. A PC's own clock can be well out - BN-INL_CTR's was nine
// seconds slow on 30 Nov 2026 - and one 30 seconds fast would have read every record as stale and
// taken over every untracked aircraft in view (FdrSync.TakeOverIfStale).
//
// Read off the Date header of the API's replies, taken as the time half way through the request. The
// header is in whole seconds, so single readings are up to half a second out either way; the median
// of the recent ones is used. The PC's clock is never changed, and waits measured on this PC alone (a
// hold, a retry) do not need this.
static class ServerClock
{
    const int Readings = 31;
    // Enough readings for the median to be trusted with a warning.
    const int Settled = 11;

    // A slower reply says too little about when the server answered.
    static readonly TimeSpan LongestRoundTrip = TimeSpan.FromSeconds(2);
    // The correction moves only when it is out by more than this, so that it does not wander with each
    // reading and put log lines written milliseconds apart out of order.
    static readonly TimeSpan Deadband = TimeSpan.FromSeconds(1);
    static readonly TimeSpan WarnBeyond = TimeSpan.FromSeconds(10);

    static readonly object Gate = new();
    static readonly Queue<TimeSpan> _readings = new();
    static TimeSpan _offset = TimeSpan.Zero;
    static bool _reported;

    public static DateTimeOffset UtcNow
    {
        get
        {
            lock (Gate)
                return DateTimeOffset.UtcNow + _offset;
        }
    }

    // For the HttpClient that calls the API. Reads the clock off each reply and changes nothing.
    public static HttpMessageHandler Reading(HttpMessageHandler inner) => new Handler(inner);

    sealed class Handler : DelegatingHandler
    {
        public Handler(HttpMessageHandler inner) : base(inner)
        {
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var timer = Stopwatch.StartNew();
            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            try
            {
                // With an Age it came from a cache, dated whenever it was stored.
                if (response.Headers.Date is { } date && response.Headers.Age == null)
                    Read(date, timer.Elapsed, DateTimeOffset.UtcNow);
            }
            catch
            {
                // Never in the way of the request itself.
            }

            return response;
        }
    }

    static void Read(DateTimeOffset date, TimeSpan roundTrip, DateTimeOffset received)
    {
        if (roundTrip > LongestRoundTrip)
            return;

        // The header drops the fraction of the second: half of one, on average.
        var server = date + TimeSpan.FromMilliseconds(500);
        var here = received - TimeSpan.FromTicks(roundTrip.Ticks / 2);

        TimeSpan offset;
        lock (Gate)
        {
            _readings.Enqueue(server - here);
            while (_readings.Count > Readings)
                _readings.Dequeue();

            var median = _readings.OrderBy(r => r).ElementAt(_readings.Count / 2);
            if ((median - _offset).Duration() > Deadband)
                _offset = median;

            if (_reported || _readings.Count < Settled)
                return;

            _reported = true;
            offset = median;
        }

        var seconds = Math.Abs(offset.TotalSeconds);
        var direction = offset > TimeSpan.Zero ? "slow" : "fast";
        ActionLog.Log("OzServer", $"This PC's clock is {seconds:0.0}s {direction} against OzServer's - allowed for", new
        {
            action = "clock_offset",
            offset_seconds = Math.Round(offset.TotalSeconds, 1)
        });

        // A notice, not an error: OzServer allows for it, but vatSys's own times come from this clock.
        if (seconds > WarnBeyond.TotalSeconds)
            OzErrors.Add(new OzServerNotice($"This PC's clock is about {seconds:0} seconds {direction}. Please sync it in Windows' Date & time settings."), "OzServer");
    }
}
