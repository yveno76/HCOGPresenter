# Changelog

All notable changes to Churchfront Screens are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## Unreleased

### Added
- Windows: HCOG Presenter offers its own updates from the planner server's downloads folder, and installs one
  when asked, opening again afterwards. Version 0.2.0.
- Windows: a first version of the app, HCOG Presenter, in `Windows`. It reads and writes the same library format.
  `Windows/README.md` lists what it does not do yet.
- Windows: ProPresenter themes come over as themes, and a song keeps the pictures and colored boxes behind its words;
  the planner's copy brings its pictures and themes too.
- Windows: once connected to the planner, the songs of its copy of ProPresenter come over by themselves, so a service's
  songs are there; a song deleted here doesn't come back.
- Windows: services published in a church's own web planner come in by themselves, off until set up on that PC, and the
  planner's copy of a ProPresenter library can be brought in.
- Windows: an installer in one file, for PCs with no internet or .NET.
- Windows: a slide editor. Drag, size, snap, align and layer text, shapes and pictures, type on the slide, format single
  words, reorder slides, edit a whole song as text, and undo and redo.
- Windows: import presentations and playlists saved from ProPresenter 7, and presentations from ProPresenter 6.
- Windows: the web remote, off in a new library. Other devices need a password and the operator's permission.
- Windows: a macro editor, and steps that run when a slide goes live. Macros that keep starting each other are stopped.
- Windows: a stage layout editor, and a choice of layout for each stage screen and look.
- Windows: a daily backup of slides and settings, in the Mac app's format, and a way to restore one.
- Windows: macros and slides can send web requests, and OSC, plain text and RossTalk to lighting and other equipment.
- Windows: control by OSC, and by plain text over TCP and UDP, all off in a new library. Other devices are heard only when their address is listed.
- Windows: one computer can follow another's live slide, off until set up on that PC.
- Windows: follow ProPresenter's live slide, off in a new library.
- Windows: a stage display for phones and tablets, at `/stage` on the web remote.
- Windows: lower thirds, with an editor and a choice for each screen and look.
- Windows: text effects (glow, gradients, boxes behind lines, letter spacing, lists, scrolling) and words that animate in, by themselves or with each Next.
- Windows: a timer editor, with service times and steps that run at a set time.
- Windows: a message editor. What an operator is typing into a message is kept when the library changes.
- Windows: choose what Show mode shows, locks or hides.
- Windows: music playlists with crossfades, shuffle and repeat.

## 0.2.0 - 2026-12-01

### Added
- MIDI note map: notes select playlists and items, fire slides, clear layers and run macros.
- Presentation API: answers the requests documented for ProPresenter's network API on a port of its own, so
  playback and show apps built for that API can drive the app.
- Follow ProPresenter: shows the slide ProPresenter has live, read through its published API.
- `Tools/dev/run_selftests.sh`, contributor docs and a CI build.

### Changed
- Self-tests are compiled into debug builds only.
- The app's folders and NDI outputs use its name: a new library goes in Documents/Churchfront Screens, recordings in
  Movies/Churchfront Screens, and NDI outputs appear as "Churchfront Screens <name>". A Mac with an existing
  CueScreens folder keeps using it, so no library or recording moves. NDI receivers set up for "CueScreens <name>"
  need to pick the new source name once.
- NDI loads only the shared NDI runtime (installed from ndi.video; it comes with the free NDI SDK for Apple), not
  copies inside NDI's own apps. A Mac with only NDI Tools needs the runtime installed once. Screen Setup links to
  ndi.video next to the NDI output.
- The Chord Charts folder is the folder last picked a chart from, or Documents/Chord Charts, instead of a fixed
  company folder.
- The packaged app and the Claude connector include LICENSE and NOTICE; Settings, About opens them. NOTICE gives the
  KJV text's source and says it isn't public domain in the United Kingdom.
- CI runs the main self-test suite on every pull request.
- Release builds no longer carry the path of the folder they were built in.

### Security
- The new integrations are off in a new library, reach other computers only through Setup > Network, and can't be
  switched on by the Claude connector.
- The web remote keeps its password for the open tab only, not in the browser for good, and an address that gets the
  password wrong five times in a minute is refused for a minute.
- Churchfront Sync over UDP carries only playback position (song, section, transport). Cue and command messages,
  which act on the screens, need a TCP connection, since a UDP sender's address can be faked.
- Apps found on the network by Bonjour (Churchfront Sync playback apps, Churchfront Tracks show feeds) are judged by
  the address they reach, against Setup > Network, before anything they send is acted on or they get slide text.
  Apps on this Mac always pass, whether Bonjour finds them on loopback or the Mac's own network address.
- Changing Setup > Network closes open connections the new setting no longer allows (control ports, Sync and
  Churchfront Tracks).
- Network commands are refused when what they do would put another app's window or a camera on screen, however
  they're worded ("go to camera", a media bin item, a canvas command). Macros and text mappings set up here still can.
- Every connector tool that reads a file back to Claude (import, chord charts, audio timing, documents) asks first
  for a path outside the usual document folders.
- A macro or slide action Claude adds that sends RossTalk asks first, like HTTP, TCP, UDP and OSC. Every action type
  now says whether it sends off this Mac, so a new one can't be missed.
- The Churchfront Tracks address set by hand is the operator's setting; Claude can set it only with a yes.
- Sync, Churchfront Tracks and connector messages have a size limit, and Sync takes at most 32 connections.
- The web remote's password is kept in the keychain (moved from the app's preferences on first launch).
- Release builds ignore the Planning Center test settings (`CUESCREENS_PCO_BASE`, `CUESCREENS_PCO_TOKEN`), so
  Planning Center credentials only ever go to Planning Center.

## 0.1.0

- First public release.
