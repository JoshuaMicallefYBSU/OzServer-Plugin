# Changelog

Every release of the OzServer plugin, newest first. Versions follow `MAJOR.MINOR.PATCH`; each is
tagged `v<version>` on GitHub, and the plugin DLL's FileVersion is the same number. Entries up to
0.3.1 are the notes published with each GitHub release.

## [0.5.0] - 2026-12-26

Stability improvements!

### Added

- **Departures are offered straight to the controller who works them next.** Before a flight takes
  off, OzServer settles who that is - from the departure frequency on its OzStrips strip, or the
  aerodrome's autofill rules - and every controller's vatSys is told the same. As it gets airborne it
  is offered to them alone: with SY_APP and SY_DEP both online, a departure on SY_DEP's frequency goes
  to SY_DEP, and SY_APP has nothing to accept or pass on. The next controller needs this version too;
  if they don't have it, the departure goes where vatSys sends it, and is handed on once accepted.
  Once a flight plan is activated, vatSys lets only that next controller change it.

### Changed

- **Much less data is used.** What the plugin sends and receives is compressed, the sector check it
  makes every 3 seconds is answered with nothing when nothing has changed, and the list of flights is
  read when a label or handoff changes rather than every time an aircraft moves. Labels and sectors
  update as quickly as before.
- **Fewer controllers report the same aircraft.** Your plugin now waits 40 seconds, not 30, before
  reporting an untracked flight in another controller's place. Most of those flights were still being
  reported by their own controller.

### Fixed

- **Reconnecting no longer hands off flights that left long ago.** After a reconnect, a flight
  already on its way could be taken for a new departure and handed to the departures controller of
  the aerodrome it had left. Only a flight that takes off while you are connected is handed off now.
- **Departures you accept are handed on.** vatSys offers you a departure as it gets airborne, and it
  is yours once you accept it. OzServer looked only at the moment of take-off, before you could have
  accepted, so it never handed one on. It now waits for you to accept, for as long as vatSys keeps
  offering.

## [0.4.3] - 2026-12-26

### Changed

- **Ready for OzServer's move to the OzSystems organisation on GitHub.** The plugin now accepts its
  updates from the repository's new address as well as the old one. Nothing else changes, and there
  is nothing you need to do.

## [0.4.2] - 2026-12-25

### Fixed

- **With only enroute online, departures go to whoever owns the TMA.** When an enroute controller
  owns the TMA above the aerodrome on OzServer, its departures are handed to them, whichever enroute
  frequency is on the strip. OzStrips fills the strip with the first enroute frequency online, which
  could be somebody else's: with GUN owning Sydney's TMA and BIK online too, the departure went to
  BIK. An enroute frequency typed on the strip by hand gives way too, as the two can't be told
  apart. A TMA frequency on the strip is still followed, and so is any frequency on it when an
  approach controller owns the TMA.
- **A departure frequency nobody holds no longer stops the handoff.** The departure goes to whoever
  owns the TMA above the aerodrome. If nobody does, it is left to vatSys as before.
- **Frequencies used in two places are matched to the right one.** Some are shared around the
  country - 123.0 is both Sydney Departures and Burnett - and a departure could go to the controller
  of the wrong one. The sector nearest the aerodrome is now the one meant.

## [0.4.1] - 2026-12-24

### Changed

- **Departures go to the frequency on their OzStrips strip.** When a departure frequency is set on
  the flight's strip, that is the one OzServer hands the departure to - so a frequency changed on the
  strip by hand is followed. With none set (no OzStrips window open, say, when APP is working alone),
  the aerodrome's autofill rules choose it, as in 0.4.0. If nobody holds the strip's frequency, the
  flight is left to vatSys.
- **Only departures that get airborne are handed off.** A departure time entered by hand while the
  aircraft is still on the ground is left to vatSys, as it always was; the handoff waits for the
  aircraft to be seen airborne.
- **Nothing changes without OzStrips.** With OzStrips not installed, or no autofill file for the
  aerodrome, departures are left to vatSys's own behaviour.

## [0.4.0] - 2026-12-24

### Added

- **Departures are handed to the controller on their departure frequency as they get airborne.**
  OzServer works out each departure's frequency from the aerodrome's OzStrips autofill file - the
  same frequency OzStrips puts on the strip, from its runway, SID, route and radial - and hands the
  tag to whoever holds that frequency the moment the flight departs: the controller who owns that
  sector on OzServer, including one extended into it, or a controller on the network with it primed.
  Only for a flight you are tracking, and only once. Nothing changes - vatSys behaves as it always
  has - at an aerodrome with no autofill file, when none of the listed frequencies is held, when the
  frequency is your own, or when you have already handed the flight to somebody.

### Changed

- **No more limit on ENR extensions.** You can extend into as many enroute positions as you need:
  OzServer no longer stops you at four or six extensions, no longer shows the "Maximum sectors
  reached" message, and no longer looks up your VATSIM hours.
- **Instructor connections take no sectors on their own.** Logged on as an instructor (`SY_I_APP`)
  alongside the controller working the position, you are no longer given the position's sectors on
  logon, transmitting on the trainee's frequency takes and asks for nothing, and you are not counted
  as staffing the position. You can still take or request sectors from the Sectors window.

### Fixed

- **Your own frequency is your primary again after a reconnect.** When you reconnected while
  extended, your extensions' frequencies could come back on Transmit before your own, and the first
  one back became your primary - so pilots in vPilot and the network's maps showed an extension's
  frequency (ARL instead of GUN, say), and the maps showed your extensions wrongly too. Your own
  position's frequency now goes back on Transmit first, and the others follow it. If your own
  frequency is slow to come back, the others still come back on Transmit rather than being left
  off.
- **No more false error on a SweatBox.** Connecting to a SweatBox could put "Couldn't read flights
  from OzServer to bring back" in the Errors window, though nothing was wrong: only sector ownership
  runs on a SweatBox, and OzServer no longer asks for flights there.

## [0.3.9] - 2026-12-15

### Fixed

- **OzServer's windows open without errors after an update.** In the session OzServer updated
  itself as vatSys started, every OzServer window - the Sectors window, the Arrival List and the
  message windows - put an error in the Errors window ("CustomScrollBar ... does not have a
  resource") instead of opening properly. 0.3.8.9 fixed the windows themselves
  but not vatSys's scroll bar inside them. They now open normally, scroll bar included.

## [0.3.8.9] - 2026-12-15

### Changed

- **On a SweatBox, OzServer now handles sector ownership only.** Claiming, requesting and handing
  over sectors, the Sectors window and VSCS work as on live VATSIM. Everything else is left to
  vatSys: flight plans aren't shared or brought back, tags don't move with sectors or come back
  after a disconnect, flights aren't coupled or activated automatically, and the ATIS, Arrival Lists,
  TAS checks and FMP display levels are vatSys's own.

### Fixed

- **vatSys no longer closes when you open an OzServer window after an update.** When OzServer
  updated itself as vatSys started, its windows could not be built in that session: opening the
  Sectors window or the Arrival List closed vatSys, and the message windows could do the same. They
  now open normally, and a window that does fail to open is reported in the Errors window instead
  of closing vatSys.
- **Arrival List strips can be dragged all the way down the window.** A strip dragged below the
  last one in the list disappeared once it passed the end of the list. It now follows the mouse to
  the bottom of the window, and dropping it anywhere below the list puts it last in the sequence.
- **Flights departing under your airspace are no longer activated and flashed at you.** A flight
  climbing out of an aerodrome below a sector you hold, such as Dubbo under BKE, counted as outside
  your airspace and was activated as an inbound, flashing its tag at you as a handoff. It is now left
  pre-active for you to activate when the pilot calls, as for one departing inside your sector.

## [0.3.8.8] - 2026-12-14

### Added

- **A recommended TAS for flights running early or late.** The TAS checks now send when each leg
  began and the TAS it was flown at, so the OzServer console can show the TAS that would have got
  vatSys's estimate right, to the nearest 10 kt.

### Fixed

- **Your extra frequencies come back after a reconnect.** OzServer asked vatSys for them before the
  voice connection (AFV) was up, so vatSys showed "AFV: Could not find frequency" for each and left
  them dead on the panel: ELW reconnected with BLA, MUN and WON on Transmit and got none of them.
  They are now asked for once AFV has connected, and a line left without transceivers is asked for
  again.
- **TAS checks carry on through a reconnect or a handoff.** A flight picked up part way between
  two waypoints, after a reconnect, a vatSys restart or a handoff, now keeps the leg already being
  timed, so the next waypoint is still checked. VOZ867's ARRAN went unrecorded after a restart.

## [0.3.8.7] - 2026-12-14

### Added

- **TAS checks for the OzServer team.** For every flight you track, OzServer now checks whether it is
  flying the TAS in its flight plan, as the OzTAS plugin did: each leg is timed against vatSys's
  estimate, while the aircraft is within 4,000 ft of its RFL, on its route and not vectored. The
  checks go to the OzServer console only. Nothing changes in vatSys.

## [0.3.8.6] - 2026-12-10

### Fixed

- **Rejecting the "request this sector?" prompt no longer crashes vatSys.** Choosing Reject after
  transmitting on a frequency another controller holds put the line back on Receive from the
  button click, which sent vatSys's audio update into an endless loop until it closed. The same
  could happen from any OzServer button that changes a VSCS line, including the Sector
  Configuration window's; every one of them is now safe.

## [0.3.8.5] - 2026-12-09

### Fixed

- **The 150 hours for six ENR extensions now match stats.vatsim.net.** Your hours at C1 and above
  are added up from every ATC session VATSIM has on record, as stats.vatsim.net shows them. VATSIM's
  summary totals, used until now, could leave whole sessions out and keep a controller with more
  than 150 hours on four extensions.

## [0.3.8.4] - 2026-12-09

### Fixed

- **Switching off a sub-sector's frequency no longer gives the sub-sector away** while you hold the
  sector above it. Its airspace is worked on that sector's frequency, so it stays yours. To give it
  away, drop it in the Sector Configuration window.
- **Taking back a sub-sector under a sector you hold no longer adds its frequency.** It is added
  like MAE under BLA: the airspace comes back with no new VSCS line, and an idle line of its own is
  cleared from the panel.
- **Flight plans with no radar return now move with their sector.** When a sector changes hands,
  the tags you hold in it are handed over whether or not they are coupled to a radar return. An
  uncoupled flight goes with the sector it is controlled from, or with the sector its flight plan
  places it in. They are also shown in the preview of what a sector will bring with it, and accepted
  without flashing on the receiving side.

## [0.3.8.3] - 2026-12-06

### Added

- **The SAR time is shared between controllers.** vatSys keeps a flight's SAR time on the scope it
  was set on only. It now goes with the tag like the rest of the label: every controller sees the
  SAR time the tracking controller has set, and it stays with the flight through a handoff, a
  sector change and a reconnect. Clearing it clears it for everyone.

## [0.3.8.2] - 2026-12-05

### Fixed

- **Collapsing a heading in the Sector Configuration window no longer leaves a hidden row
  selected.** The selection moves to the heading you collapsed, as it did before 0.3.8 (or clears,
  where the heading cannot be selected). The arrow button no longer moves a sector you cannot see,
  and the Up and Down keys work straight away.
- **A sector list that would contain itself is refused instead of closing vatSys.** Since 0.3.8 the
  lists would have looped on such a row until vatSys closed without a message; the row is now
  refused, and reported in the Errors window, as it was before 0.3.8.

## [0.3.8.1] - 2026-12-05

### Added

- **Relief and instructor callsigns are recognised.** Logging on as ML__APP is logging on to ML_APP:
  you are given its sectors, its frequency is yours, and other controllers' clients treat you as
  ML_APP. An instructor's ML_I_APP works the same way, for an I1 or I3 rating only.

### Fixed

- **vatSys could crash when Apply gave you a sector.** Taking a sector's frequency off the VSCS
  panel, then picking the sector up again in the Sector Configuration window and pressing Apply,
  could close vatSys without a message (Wonthaggi, under Huon). What Apply sets up after it
  succeeds - the sector on the scope, its frequency on the panel and on Transmit - now runs once
  the click has finished, as it already did for a sector handed over by another controller.
- **One lost sync no longer opens the Errors window.** A single poll of OzServer that timed out showed
  "Couldn't refresh sector state from OzServer" at once, and reported it to the OzServer team, though the next
  poll a few seconds later caught up. It is now shown only after three syncs in a row have failed.

## [0.3.8] - 2026-12-03

### Changed

- **The plugin's windows are drawn with WPF.** The Sector Configuration window, the Arrival List,
  the prompts and notices, the OzServer announcement and reply windows, and the SELCAL debug
  window keep vatSys's own window frame and look the same, but what is inside them is now WPF,
  styled with [vatSysToolbox](https://github.com/YuKitsune/vatSysToolbox). The Sector Configuration
  window's lists scroll with vatSys's scroll bar directly, without the workarounds the WinForms
  tree needed to keep its own scroll bar hidden.

## [0.3.7.2] - 2026-12-01

### Fixed

- **A frequency could be missing after a crash, though you still held its sector.** The frequencies
  you were transmitting on were not always remembered: not if you had left the VSCS panel alone for
  two hours, not if the plugin had put you on one itself, and not if vatSys had yet to report your
  position when you reconnected. A sector worked under another (Wonthaggi, under Huon) then came back
  without its line. All three are fixed, and a line still to be put back is no longer removed.

## [0.3.7.1] - 2026-12-01

### Added

- **HF and VHF positions are kept apart.** A controller logged on to an HF position (Brisbane Radio)
  can no longer open a VHF sector, nor one on a VHF position an HF sector: the two cannot be
  cross-coupled. Transmitting on one, or adding it in the Sectors window, says so and adds nothing.
  Howe stays with Tasman, which it belongs to. FMP positions are not affected.

- **The live map shows aircraft on ADS-C.** An aircraft with no radar return is drawn with
  vatSys's ADS symbol rather than the arrow. Until now the map could not tell the two apart.

### Fixed

- **HF frequencies are never cross-coupled.** Gaining a sector worked on HF (Brisbane Radio) added
  its frequency to the VSCS panel and put it on Transmit, coupled to the one you were on. HF lines
  are no longer added or switched on for you, nor is any other line put on Transmit while you are
  transmitting on HF: it goes on Receive.

- **Leaving an HF frequency no longer releases its sector.** HF is worked one frequency at a time, so
  switching from one to another gave the first sector up. Release HF sectors in the Sectors window.

- **A sector could be shaded as yours without being yours.** One you had released from your
  position's group came back onto the scope when you reconnected, though OzServer did not record it
  as yours. It is now taken off again, and transmitting on its frequency claims it.

## [0.3.7] - 2026-12-01

### Fixed

- **Handoffs accepted quickly are no longer refused.** An offer reached OzServer up to five seconds
  after it was made, so a receiver who accepted sooner was refused, and their updates with it. An
  offer, and its withdrawal, is now sent at once.

- **A refused update is no longer taken as sent.** The plugin did not read OzServer's answer, so a
  cleared level, scratchpad or route it had refused was not sent again for up to a minute. It now
  goes again with the next update, and within two seconds while you are tracking the tag.

- **Late updates for tags you have handed over are not sent.** Updates queued before the other
  controller accepted went out afterwards under your name, and were refused.

- **Your sectors stay on the scope when their own controller logs on.** vatSys took a sector you
  held off you the moment the controller it belongs to connected, and OzServer put it back a
  moment later. vatSys no longer does this for sectors you hold on OzServer: they stay yours until
  they are requested and you accept, or until you release them.

- **Aircraft in airspace worked without the plugin are reported steadily.** Inside a sector held by
  a controller without the plugin, every client waited for that controller to report, then several
  took the aircraft over and stopped again in turn, leaving positions up to 40 seconds old. They
  are now left out of that choice, so one client reports each aircraft throughout.

- **A tag held for a disconnected pilot is kept on OzServer.** It could be cleared from the record
  within seconds of the pilot dropping out, though it was being held for you to take back.

- **The five-minute hold for a disconnected pilot is five minutes.** The tag was reported as
  dropped whenever vatSys next updated the flight, as much as ten minutes on, and one tag's hold
  could extend another's.

- **A PC clock that is out no longer matters to OzServer.** The plugin works out how far this PC's
  clock is from the server's and allows for it when deciding whether an aircraft's record is out of
  date. A clock more than ten seconds out is shown once in the Errors window.

## [0.3.6] - 2026-11-30

### Changed

- **VatpacPlugin no longer takes sectors off you.** VatpacPlugin has its own sector handling: it
  removes any sector you control whose frequency is on the VSCS panel without transmitting, each
  time anything on the panel changes. That happened about three seconds into every APP logon and
  again on every Transmit press, and OzServer put the sectors back a moment later, sometimes
  after vatSys had already let go of the tags inside them. OzServer now switches that part of
  VatpacPlugin off while it is running. The rest of VatpacPlugin is untouched, including its
  "Extending" controller-info line. **Tools > Disable OzServer** gives VatpacPlugin its sector
  handling back for the rest of the session. A VatpacPlugin version OzServer cannot do this to
  safely is left alone, and OzServer then behaves as it did before.

- **Approach and departure frequencies stay on your VSCS panel.** When you gain a terminal
  area's sectors (at logon, by request, or in the Sectors window), the sub-sector frequencies
  vatSys loaded are no longer removed. They stay as vatSys loaded them, idle, for you to switch
  on if you want them; holding the sectors does not depend on it. Enroute sub-sector lines are
  still removed (0.3.1's "fewer lines on the panel").

### Fixed

- **Pressing Receive on an idle frequency released its sector.** Receive, or Idle, pressed on a
  line that was already idle was read as you leaving that frequency, and released a sector you
  held on it. A sector is now released from the panel only when its line goes from Transmit or
  Receive to Idle.

## [0.3.5.1] - 2026-11-27

### Added

- **Times over waypoints, estimates and holds are saved to OzServer, and come back when you pick
  a tag up.** Each route point now carries the time the aircraft passed it, any estimate set for
  it (entered by a controller or received by EST), and a hold placed there with vatSys's Hold
  command, with how long it is. When a tag becomes yours (on pickup, sector change or reconnect),
  whatever your vatSys does not already have is put back: passed points, then holds, then
  estimates. Nothing you already have is changed. The live map shows all of it.

## [0.3.5] - 2026-11-27

### Changed

- **A release that is already out when you open vatSys is running by the time vatSys has opened.**
  It is downloaded, verified and started while vatSys is still loading, with no restart: an
  **OzServer update** window then says which version was installed, and has only an OK button.
  The check normally adds a fraction of a second to startup; if it gets no
  answer within 3 seconds, or the download takes more than 10, vatSys opens on the version you have
  and the update is installed in the background as before. A release published while vatSys is open
  still waits for a restart, and still offers one. The first update to arrive this way is the one
  after this release: it is the installed version that does it.

- **The enroute sector limit only applies when you log on as a CTR or FSS position.** Logged on
  as anything else (APP, TWR and the rest), you can add enroute sectors without the 4 or 6
  extension limit, and your VATSIM hours at C1 and above are not looked up.

### Fixed

- **A cleared level taken off a tag came back as the flight's RFL on other scopes.** When the
  controller tracking a tag set its CFL to NONE - an arrival cleared for the approach, say - every
  other OzServer scope showed the label empty for a few seconds and then filled it with the
  requested level, so an aircraft on final could show 360. The label now stays empty.

## [0.3.4] - 2026-11-27

### Fixed

- **vatSys's memory growing over a long session.** Two things were growing for as long as vatSys
  stayed open:
  - The sector request shading sat on the scope all session, even with nothing to shade, and
    vatSys loses a little memory for every filled shape it paints whenever the scope is panned or
    zoomed. The shading is now on the scope only while a request is showing.
  - vatSys keeps every window and menu it has ever opened - each level, time and handoff menu
    included - after it is closed. OzServer now releases them once a minute.
- A flight plan vatSys had deleted could be kept in memory for the rest of the session.

### Added

- **Inbound flights are activated automatically.** An IFR flight plan that is still pre-active,
  airborne outside every OzServer-held sector, is activated once it is within 150 nm of a held
  sector that its route enters or passes within 50 nm of. vatSys gives it a code, which the pilot
  is not told (the controller issues it on first contact as usual); no CFL is set and nobody takes
  the tag. Only the controller holding the first such sector along the route activates it, and
  every other OzServer controller's copy follows. VFR flight plans, and flights already inside a
  held sector (such as an IFR departure from inside your airspace), are still activated by hand.
- The memory line the log records every 15 minutes is followed by four more: every window in
  vatSys by the window that owns it and by type, each named with the plugin it belongs to; how
  many flight plans, radar tracks, maps, loaded assemblies and threads vatSys is holding; the
  closed windows released; and how much work the plugin itself did - time in its update handlers
  and on vatSys's display, memory allocated, and how much it fetched from OzServer. A long session
  that slows down now shows what was growing, and whether the plugin was busy.

### Changed

- The memory lines carry on after **Disable OzServer**, so a disabled session can be compared
  with a normal one. They are written to the log file only.
- Less work in the background: the flight list fetched every few seconds no longer carries each
  flight's plan and route (once OzServer is updated to match), is fetched once rather than by two
  parts of the plugin separately, and is read without a second full copy of it. The list of
  controllers online is worked out once per report rather than once per sector per controller, and
  the Sectors window does the same while it is open.
- Less work on vatSys's display: while a sector request is pending, the aircraft it would move are
  re-marked at most ten times a second rather than on every radar and flight plan update, and a
  handover no longer sends its flight plan update from the display's own thread.

## [0.3.3] - 2026-11-25

### Changed

- **OzServer How-To** is now an entry in vatSys's **Info** menu, with the profile's other browser
  entries, instead of a button of its own in the menu bar.

## [0.3.2] - 2026-11-25

### Added

- **OzServer How-To** button in the vatSys menu bar. It opens the controller guide at
  [ozserver.org/how-to](https://ozserver.org/how-to) in vatSys's own browser window.
- Ready for the [vatSys Launcher](https://github.com/badvectors/vatSysLauncher). Each release ships
  `OzServerPlugin-v<version>.zip`, with `OzServerPlugin.dll` and `LICENSE.txt` at its root, and is
  published as a normal release so the launcher can see it.
- Duplicate-install check. vatSys silently uses only one of several installed copies. OzServer now
  names the copy it's running from and each one being ignored in the Errors window, so a stale
  manual install can't shadow a launcher install.
- `Release.ps1` builds and checks a release and writes it to `artifacts\`.
- MIT licence, assembly metadata (product, description, copyright, repository URL) and this
  changelog.

### Changed

- The extension limit's 150 hours counts only controller and instructor ratings (C1 to I3). SUP
  and ADM hours no longer count.
- **Your position is yours while you answer.** When part of a position is held by someone else,
  the rest is claimed straight away rather than after the question about the held part is
  answered.
- **Taking sectors takes only what you agreed to.** Agreeing to take a sector from a controller who
  disconnected, or one without the plugin, no longer also takes sectors another such controller
  holds under the same group.
- A change the Sectors window could not apply is now listed in the result, instead of the Apply
  appearing to have worked.
- Planned changes in the Sectors window are discarded when you disconnect.
- **SELCAL Debug** only transmits when you are connected as a valid ATC position with a frequency
  on transmit, as vatSys's own SELCAL window requires.

### Fixed

- **Sub-sectors released when their VSCS line was tidied away.** Removing a sub-sector's line from
  the VSCS panel (0.3.1's "fewer lines on the panel") was read as you setting that line to Idle:
  the sub-sector was dropped from your scope with its tags and released on OzServer. Taking over a
  group, or logging on, could lose part of it this way.
- **Tags dropped when you gave a sector away.** A tag you were still working from a sector you
  handed over, but which had already flown on into another of your sectors, or had no radar
  return, was dropped to nobody. It now stays with you.
- **A failed logon released your sectors.** Pressing Connect after a drop and being refused
  ("callsign in use", a wrong password) was treated as a deliberate disconnect, which gave up the
  sectors OzServer was holding for you.
- **Cleared levels arrived late, and old ones came back.** A new cleared level could take up to a
  minute to reach OzServer. A sector transfer, a reconnect or another controller's label could then
  put the previous level back on the tag. It now goes out within seconds, and before a handoff.
- **Cancelled flight plans coming back.** A plan cancelled before departure, or one whose pilot had
  disconnected at the gate, could be re-activated on every scope and then never cleared.
- **Arrival List drags landing one place too high** when the list refreshed while you were
  dragging. The landing time also shows as `HH:mm` whatever your Windows region.
- A tag you were already handing to another controller is no longer also handed to the new owner
  of its sector, and a handoff that had to wait is not sent if the sector has changed hands again.
- An aircraft being handed to you from a sector you have requested keeps flashing, instead of
  being drawn as one that would come with the sector.
- A drop reported while OzServer was briefly unreachable is sent once it is back, so the tag is
  not handed back to you on your next reconnect.
- After a reconnect whose resume could not reach OzServer, sectors you had been handed earlier are
  no longer given back to their position's controller.
- An agreement to take a disconnected controller's sector could expire before it was used, and the
  question was asked again.
- An observer watching a controller no longer has their scope redrawn, and an error added, every
  few seconds.
- Frequencies are reported to OzServer the same way whatever your Windows region. With a decimal
  comma they were unreadable, and a controller without the plugin could lose the sectors their
  frequency stood for.
- Two vatSys windows on one PC no longer lose each other's log lines, and an update one of them
  has installed is no longer downloaded and failed by the other every five minutes.
- A failure installing an update is reported at most three times in a session, not every five
  minutes.

### Security

- The updater checks the full address of a download, not only how it starts. An address written to
  begin with this repository's releases could be made to resolve somewhere else.
- Windows account names are removed from file paths in errors before they are sent to OzServer.

## [0.3.1] - 2026-11-24 (pre-release)

OzServer Plugin v0.3.1 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Taking over sectors

- **From a controller without the plugin.** Sectors worked by a controller who isn't using OzServer can now be taken once they've handed them to you or logged off. Transmitting on one, or moving it across in the Sectors window, asks whether to take it, and reminds you that coordination and tag handoffs with them have to be done manually. Before this, the only option was to wait until VATSIM stopped listing them, which could take several minutes.
- **From a controller who disconnected.** OzServer keeps a dropped controller's sectors for a few minutes in case they reconnect. You can now take them during that time: you're told whose they are and until when they're kept, then asked whether to take them.
- **Your own position comes first.** If you log on as a position that a controller without the plugin was still covering, it's yours straight away, along with everything under it.
- **Everything under an extended sector.** A controller without the plugin who extends onto a sector, such as MUN, now holds its subsectors too, unless somebody else is working them.

#### Extension limits

- **ENR extensions follow VATPAC ATS Policy 2.13.3.** You can work your own position plus four enroute extensions, or six once you have 150 hours at C1 and above. Adding a sector past the limit, by transmitting, from the Sectors window or by request, is refused with an explanation. Nothing you already hold is taken away, and a logon, resume or handover is never limited.

#### VSCS

- **Fewer lines on the panel.** Subsector lines you now work through their primary's frequency are removed from the VSCS panel. Lines you're transmitting on, your logon station's line, and a subsector someone else holds are left alone.
- **Automatic transmit stays in your tier.** An enroute controller is no longer put on to transmit on approach lines, and an approach controller isn't put on enroute lines. When enroute covers an approach unit's airspace after it logs off, you get the airspace but not its frequency.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.3.0] - 2026-11-23 (pre-release)

OzServer Plugin v0.3.0 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Controllers without the plugin

- **Their airspace now shows as held.** A controller connected without OzServer (for example `ML-TBD_CTR` on plain vatSys) used to look like they held nothing, so their sectors appeared free. OzServer now works out what they are covering from their position, their controller information ("Extending MUN, GUN") and their frequencies. Those sectors are listed under Controlled in the Sectors window, marked **no plugin**.
- **No requests that can't be answered.** Their sectors can't be claimed or requested, because there is no plugin on their end to answer. If you try, by staging one, transmitting on its frequency or claiming a group that includes one, a notice explains that you need to coordinate with that controller directly and hand off tags manually.
- **On the live map** their airspace is tinted light orange.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.9] - 2026-11-23 (pre-release)

OzServer Plugin v0.2.9 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Arrival Lists

- **Shared Arrival Lists.** The Arrival List (`A:YSSY List`, and the others) is now OzServer's own window in place of vatSys's. It shows every departed flight inbound, with its landing time, type and global ops, in the same order for every controller.
- **One sequence for everyone.** Anyone can drag flights to reorder the list, unless the airport's FMP (`SY_FMP` for YSSY) is online, in which case only the FMP can.
- **Who is watching.** Two badges above the list show how many controllers have it open (hover to see who) and whether the FMP is online.
- **Edit global ops from the list.** Any controller can edit an aircraft's global ops directly from the list, up to the FDR's 15 characters.
- If you disable OzServer from its menu, vatSys's own Arrival List comes back.

#### SELCAL

- **SELCAL32 codes.** vatSys's SELCAL window now accepts and transmits SELCAL32 codes, with the new tones T–Z and 1–9 as well as the original A–S. Everything else about the window works as before.
- **SELCAL Debug window.** A new **SELCAL Debug** entry in the Tools menu shows how a code is checked and which tone frequencies AFV will send, to help track down a SELCAL that does not go through.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.8] - 2026-11-22 (pre-release)

OzServer Plugin v0.2.8 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Eurocat UI

- **The Airspace button opens the OzServer Sectors window.** With the Eurocat UI plugin installed, clicking **Airspace** did nothing, because the plugin hides vatSys's built-in Sectors entry that the button looked for. The button now opens the OzServer Sectors window. If you disable OzServer from its menu, the button goes back to opening vatSys's own Sectors window.

## [0.2.7] - 2026-11-20 (pre-release)

OzServer Plugin v0.2.7 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Sectors window

- **Lists draw cleanly.** Opening or closing a dropdown, or a list refreshing, could leave a stray arrow or part of a label on the wrong row for a moment. That no longer happens.
- **Dropdowns respond straight away.** Opening or closing one, and each refresh of the lists, used to hold the window up for a moment while the list was redrawn. They are now close to instant.

#### Updates

- **The update notice can be closed.** It still has its single **Restart** button, which closes vatSys and opens it again for you, but the close button in its title bar is back. Closing the notice leaves the update to apply the next time you start vatSys.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.6] - 2026-11-20 (pre-release)

OzServer Plugin v0.2.6 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Updates

- **Restart from the update notice.** When an update has downloaded, the notice now has a single **Restart** button. It closes vatSys and opens it again for you, so you no longer have to reopen it by hand. If you are connected, vatSys still asks you to confirm before it exits.
- **The notice stays until you restart.** It can no longer be closed, but you can move it aside and keep working behind it.

You will first see the new notice with the update after this one: the notice is shown by the version you are running when an update arrives.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.5] - 2026-11-19 (pre-release)

OzServer Plugin v0.2.5 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Sectors window

- **One pair of buttons.** The separate Apply and Cancel buttons at the bottom are gone. The two buttons under Planned Changes now do the job of whatever you have selected:
  - **Apply Changes** and **Cancel**, for the changes you have planned.
  - **Cancel Request**, with a request selected under Request Sector Jurisdiction. It takes back a request you have not sent yet, or withdraws one you have.
  - **Accept** and **Reject**, with an incoming request selected under Release Sector Jurisdiction.
- **The arrow is always there.** It is greyed out when there is nothing for it to move, and with a request you have not sent yet selected, it takes that request back out before you apply.
- **No more duplicates in Available.** A sector another controller holds on OzServer is listed under Controlled only, and you request it from there.
- A notice along the bottom shows the plugin version and who to contact while OzServer is in testing.

#### Updates

- **Updates arrive within minutes.** The plugin now checks for a new version every 5 minutes instead of every 6 hours. When one has downloaded, a notice tells you; close and re-open vatSys when convenient to apply it. Your AFV frequencies, sectors and aircraft tags are kept for when you reconnect.

#### Fixed

- **A dropped tag got its old cleared level back.** When a tag is dropped, vatSys clears its cleared level, but the plugin then put the old level back on every scope. It now stays cleared.
- **Two controllers reporting the same flight.** A controller who had tracked a flight earlier could keep reporting it to OzServer alongside the controller whose sector it was in, with the two reports overwriting each other. Only the controller whose sector the flight is in reports it now.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.4] - 2026-11-19 (pre-release)

OzServer Plugin v0.2.4 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### New

- **OzServer Announcements.** The OzServer team can now send notices straight to your vatSys: a known problem, a release to install, or a question about something they have seen. They pop up with a sound, and when replies are allowed you can answer from the popup.
- **Quieter API restarts.** When the OzServer API restarts (every update to it does), it now tells the plugin first. Errors that only mean "OzServer isn't answering" are held back until it is back, usually within seconds, instead of opening the Errors window over your scope.

#### Fixed

- **Reconnecting lost your extension and tags.** If you disconnect while extending into another position and reconnect, you now keep its sectors and tags. Before, they were handed back to that position's controller if they were online, and the hand-back could take your own sector with it.
- **Taking over a position gave you nothing to transmit on.** When you gain another position's sectors, by request or in the Sectors window, its frequency is now added to your VSCS panel and put on transmit. On a full panel, an idle frequency makes way. Extensions you were working come back on transmit after a reconnect too.
- **Tags dropped when a pilot reconnects.** vatSys drops your tag the moment its pilot disconnects. If the pilot is back within 5 minutes, the plugin now takes the tag back for you, even if the aircraft was still in the sector before yours.
- **Losing infill when a position's controller logs on.** If you hold a sector and its own controller connects, the sector stays on your scope until they request it and you hand it over.
- **Logging on asked for your position automatically.** If someone else holds your position, you are now asked first: "Request [sector] from [controller]?", with **Request Sectors** or **No**.
- **Incoming sector requests were easy to miss.** A request now opens the Sectors window, and its sound plays in your headset rather than through your speakers.
- **Request colours on ground maps.** Request shading is now drawn only on the main scope and ASD windows, not on ground (ASMGCS) windows.
- **Popup buttons.** Buttons such as "Close vatSys" now fit on one line.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.3] - 2026-11-17 (pre-release)

OzServer Plugin v0.2.3 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Fixed

- **Tags lost straight after reconnecting.** Your tags were handed back on reconnect, then dropped again a few seconds later when another plugin briefly took your extended sectors out of vatSys. For the first 30 seconds after a tag is restored, losing it like this is no longer treated as you dropping it, and the tag is taken back automatically.
- **Sub-sectors you dropped came straight back.** A sub-sector you release from a group you keep now stays released. It is no longer reclaimed by a VSCS transmit press, a retry, or reconnecting within 5 minutes under the same callsign.
- **Logging on claimed the wrong position.** If a display position was open in vatSys before you connected, its sectors could be claimed instead of your logon position's. Claiming now starts from your logon position.
- **Taking over a position from the previous controller.** If you connect under the same callsign as a controller who left less than 2 minutes ago, you now take over the position's sectors and the tags inside them. Sectors they were only extending into are not handed over.
- **Tags given to the wrong controller.** When airspace changes hands other than by a handover (a disconnect, or a claim on a dropped controller's sector), its tags are now left with nobody, to be picked up by hand. Logging on also no longer picks up unowned tags in your airspace automatically. Only your own tags, and those of a position you take over, come back by themselves.
- **Flights coupled off their route stayed undeparted.** A flight coupled to its radar track while off its route now has its departure recorded, so the Depart menu item is no longer left showing.
- **Finished or cancelled flight plans came back.** A flight plan you finish or cancel is now removed from OzServer, so other controllers' clients no longer bring it back.
- **Sectors window:**
  - A released sub-sector no longer stays shown under its group.
  - A sub-sector you dropped from a group can now be found under Available and taken back.
  - Sectors that cover each other no longer nest inside each other over and over.
- Reconnecting quickly could let a claim land before your position handover arrived.

#### Changes

- **Requested Changes** has new headings: **Request Sector Jurisdiction**, **Transfer Sector Authority** and a new **Drop Sectors** list. Drop Sectors shows what Apply will release, and those sectors are shaded red on the scope while the Sectors window is open.
- **OzServer Sectors** in the Settings menu is now just **Sectors**, in place of vatSys's own Sectors... entry.
- **The OzServer Settings window has been removed.** The plugin always connects to the OzServer API.

#### Diagnostics

- The log now explains why an aircraft was not coupled to its flight plan, at most once every 5 minutes per aircraft.
- Tags lost straight after a reconnect are logged, so we can see how often it happens.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.2] - 2026-11-16 (pre-release)

OzServer Plugin v0.2.2 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Fixed

- **More freezing on slower PCs.** Following on from v0.2.1, the plugin does much less work on vatSys's display. The Sectors window no longer rebuilds its list of online controllers on every update from every controller - it is redrawn only while open, at most once a second. Aircraft positions are worked out at most once per report interval instead of on every radar update, and the sector request shading is only recalculated when the sectors in it change.
- **Activated flights on the ground went stale on OzServer.** vatSys doesn't couple an aircraft below 50 kt, so a flight that had been activated at the gate or while taxiing was never reported until its take-off roll. These flights are now reported from the aircraft's own position. Logging on does not take jurisdiction of aircraft that haven't departed yet.
- **Labels of flights tracked by a controller not using OzServer.** Their cleared level, scratchpad and global ops are now kept up to date on OzServer, instead of keeping whatever the last OzServer controller had set.
- **TMA (approach and departure) sectors handed aircraft over automatically.** When a TMA sector changes owner, its aircraft are no longer handed over automatically. They stay tracked by you until you hand each one over yourself, as with any other manual handoff.
- **Logging on asked another controller for a sector that was theirs.** A sector held by the controller logged on as that sector's own position is now left with them, instead of being requested from them.
- **Reconnecting could leave tags with the wrong controller.** Working out other controllers' positions now counts your own session, so a controller reconnecting no longer has their own sectors' tags treated as somebody else's.
- **Sector request shading could go missing** if it was set while vatSys was reloading its maps. It is now put back on the next redraw.

#### Updates

- **Checks for an update as soon as vatSys opens**, rather than two minutes later, so you hear about a new version before you connect. If the network isn't ready yet, it tries again shortly after.
- **A new update window.** When a new version has been downloaded you are told which version you are running and which was found. Updating is highly recommended, and the window's **Close vatSys** button closes vatSys so the new version loads when you reopen it.
- **The plugin version is shown in the Sectors window's title**, so you can tell at a glance which version you are running.

#### Diagnostics

- The log now records when vatSys's display stops responding for more than a second, and vatSys's memory use every 15 minutes. This helps track down any freezes that remain.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.1] - 2026-11-16 (pre-release)

OzServer Plugin v0.2.1 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### Fixed

- **vatSys freezing on slower PCs.** While a sector request was pending, the plugin redrew every map on every scope each time any aircraft updated, and the sector request shading redrew them every two seconds even when nothing had changed. In busy airspace this could freeze vatSys. The plugin now redraws the maps only when something on them has actually changed.

If you turned OzServer off because vatSys was freezing, restart vatSys once this version has installed and leave it on.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.2.0] - 2026-11-16 (pre-release)

OzServer Plugin v0.2.0 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### New

- **Everyone sees the same label.** On tags you aren't tracking you now see the tracking controller's cleared level, scratchpad and global ops, even if you connected after they set them or they have since logged off.
- **Off-track deviations are shared.** A deviation set by the tracking controller is saved on OzServer and shown to every controller, and comes with the tag when it changes hands.
- **The "C" stays yours.** It is saved on OzServer and comes back to you when you reconnect, and goes to whoever takes over your sector. Other controllers no longer see it, and it is not passed on in a handoff.
- **Controllers without the plugin.** OzServer now knows who is running the plugin. A tag handed to a controller without it is kept up to date by someone who has it, instead of sitting in handover.
- **Logging on picks up your traffic.** An aircraft nobody is working inside your sectors when you connect is taken straight into your jurisdiction, with no flashing handoff.
- **Route sector crossings.** The live map shows each route's sector crossings by their vatSys sector name, including the zones vatSys inserts into a route.

#### Fixed

- Logging on while the approach controller below you was online briefly took their sectors, and could take a tag they were working.
- A tag lost its cleared level on other controllers' scopes when its controller disconnected and reconnected.
- A tag you dropped could be picked straight back up when you, or the next controller, connected. A dropped tag now stays unowned until someone picks it up.
- Aircraft only passing through your airspace could be handed to you automatically. Tags now move automatically only with a sector transfer or your own reconnect.
- Overlapping sector volumes were shaded darker where they overlapped. Requested sectors are now shaded once, with the boundaries still drawn.
- An approach position could be listed under Centre in the Sectors window when an enroute controller's sector grouping covered it.
- A cleared level picked up from another controller could be lost on the next update.

#### Changed

- **Label colour.** Whether a cleared level shows as new or acknowledged is no longer carried between controllers; vatSys resets it whenever a tag comes under your jurisdiction.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.1.9] - 2026-11-16 (pre-release)

OzServer Plugin v0.1.9 prerelease.

If you already have the plugin installed it updates itself: this version is downloaded in the background and takes effect the next time you start vatSys.

#### New

- **Disable OzServer.** *Tools → Disable OzServer* takes OzServer out of your session and gives you plain vatSys back until the next restart.
- **Reconnecting brings more back.** As well as your sectors and tags, a reconnect now restores the VSCS lines you were transmitting on and the traffic picture, and tags come back with their cleared level, scratchpad and label data.
- **Label data follows a tag.** Cleared level, scratchpad and label data are carried across a sector handover.
- **Receive keeps a sector.** Only dropping a VSCS line to Idle releases it; Receive keeps the airspace and its aircraft.
- **Transmitting on someone else's sector asks first.** You are shown what they hold and asked whether to send a request.
- **Logging on to a covered position.** If someone is covering your position when you log on, your client sends them one request for all of it. Nothing moves until they accept.
- **Flow positions.** An FMP position gets the 998-999 level filter, and can take enroute or TMA airspace only as temporary relief, by request.
- **Couple assist.** An activated flight plan is coupled to the radar track with its callsign when vatSys's own check will not.
- **Untracked flights stay current.** An activated flight nobody is tracking is kept up to date on OzServer by the controller responsible for it.

#### Fixed

- Reconnecting without restarting vatSys could leave you with none of your position's sectors and no request sent for them.
- Applying a change that both gave up and gained sectors could claim the given-up sector straight back.
- Pressing Transmit on your own frequency did nothing once your position's sector had dropped off your list.
- A finished flight could reappear as a ghost seconds later - after a pilot disconnected, or after you finished it yourself.
- Couple assist repeatedly re-coupled a Mode C-only track squawking the wrong code.
- A slow connection could stop every tag being restored after a reconnect.
- Several faults that could close vatSys now show a line in the Errors window instead.

#### Changed

- **Updates.** The plugin asks OzServer which release to install and falls back to GitHub. Downloads still come only from this repository's releases and are checked against their published checksum.
- **Error reporting.** Errors the plugin shows you are forwarded to OzServer with your log, so the maintainers see them as they happen.
- **Removed.** Shared map drawing and notes are no longer part of the plugin.

Report problems on the [issue tracker](https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/issues/new/choose) with your `Documents\vatSys Files\ozserver_<date>.txt` log attached.

## [0.1.8] - 2026-11-11 (pre-release)

OzServer Plugin v0.1.8 prerelease.

Tags come back after vatSys is closed and reopened. The plugin used to look for the tags OzServer handed back the instant it reconnected, before vatSys had loaded any flight plans, found none, and gave up - so restarting vatSys lost every tag you held. It now keeps trying for up to 90 seconds while the flight plans, radar tracks and your sectors load, leaves alone any tag another controller has picked up in the meantime, and logs what it is waiting on and why a tag did not come back.

## [0.1.7] - 2026-11-10 (pre-release)

OzServer Plugin v0.1.7 prerelease.

Reliability fixes: the live event stream connects again (it had been refused since server isolation, leaving the plugin on its fallback polls), SweatBox-1 and SweatBox-2 are recognised again after the Australia profile renamed them, and shared drawings and notes keep refreshing when the stream is down. A removed cleared level no longer comes back on the next controller's tag after a transfer, a primary taking its group back stops at its own position, the conflict prompt no longer blocks the vatSys window and withdraws itself after a minute, background failures are reported once per two minutes instead of on every attempt, an unchanged ATIS is re-sent every 20 minutes so it isn't aged out, and one hung ownership poll can no longer hold up the rest.

## [0.1.6] - 2026-09-29 (pre-release)

OzServer Plugin v0.1.6 prerelease.

Reliability fixes: resumed sectors (and the tags inside them) now survive a reconnect, shared notes and drawings no longer duplicate or linger after a disconnect, OzServer stays quiet on unsupported servers (LocalHost, unrecognised SweatBox) instead of raising errors, and several timing and threading edge cases are closed.

## [0.1.5] - 2026-09-02 (pre-release)

OzServer Plugin v0.1.5 prerelease.

Includes improved sector request notifications, requested-sector highlighting, clearer sector descriptions, and refined message dialogs.

## [0.1.4] - 2026-09-02 (pre-release)

FDR state saving and graceful reconnect recovery, allowing strips to be restored immediately when a controller disconnects and reconnects within five minutes.

## [0.1.3] - 2026-09-01 (pre-release)

Prerelease build of OzServer Plugin v0.1.3.

- Restores sectors and their still-owned tags safely after a short reconnect
- Prevents observer sessions from using the resume path to regain sectors
- Adds grouped sector-request prompts with batch accept/reject
- Adds observer position mirroring without allowing observer claims
- Stops automatically enabling VSCS transmit when ownership is gained
- Preserves the upstream sector-window fixes
- Uses the tokenless, no-datafeed-verification API client

The ZIP contains OzServerPlugin.dll at its root.

## [0.1.2] - 2026-09-01 (pre-release)

Prerelease build of OzServer Plugin v0.1.2.

- No shared token and no server-side VATSIM datafeed verification
- Uses vatSys's immediate local connection state and reported CID/callsign
- Event-driven sector and FDR synchronization with polling fallback
- More reliable default-sector claiming during connection startup
- Migrates the former ozserver.org default to api.ozserver.org

The ZIP contains OzServerPlugin.dll at its root.

## [0.1.1] - 2026-09-01 (pre-release)

> **Patched build:** The v0.1.1 download was rebuilt from the current `dev` branch to bundle the silent updater for new installations. The version number remains v0.1.1.

#### What's Changed
* Initial update for dev branch by @RealLeviticus in https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/pull/1
* Bundle the silent plugin updater in the v0.1.1 download

#### New Contributors
* @RealLeviticus made their first contribution in https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/pull/1

**Full Changelog**: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/commits/v0.1.1

[0.3.2]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.3.2
[0.3.1]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.3.1
[0.3.0]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.3.0
[0.2.9]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.9
[0.2.8]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.8
[0.2.7]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.7
[0.2.6]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.6
[0.2.5]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.5
[0.2.4]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.4
[0.2.3]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.3
[0.2.2]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.2
[0.2.1]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.1
[0.2.0]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.2.0
[0.1.9]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.9
[0.1.8]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.8
[0.1.7]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.7
[0.1.6]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.6
[0.1.5]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.5
[0.1.4]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.4
[0.1.3]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.3
[0.1.2]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.2
[0.1.1]: https://github.com/JoshuaMicallefYBSU/OzServer-Plugin/releases/tag/v0.1.1
