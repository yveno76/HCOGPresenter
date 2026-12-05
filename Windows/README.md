# HCOG Presenter for Windows

A Windows version of Churchfront Screens, written in C# and WPF. It is based on the Mac app in this repository
(Apache 2.0, see `LICENSE` and `NOTICE`) and keeps its library in the same file format.

## Run it

Needs Windows 10 or 11 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). From this folder:

    dotnet run -c Release

To put it on another PC, make the installer, one file that needs no internet, administrator or .NET there:

    powershell -ExecutionPolicy Bypass -File Setup\make.ps1

It is `Release\HCOG Presenter Setup.exe`. Add `-Test` to try it out in a temporary folder too.

The library is in `Documents\HCOG Presenter`. Set `CUESCREENS_LIBRARY` to use another folder.
No screen has an output at first: choose a display for each one under Screens.

## Control it from a phone

Turn on the remote under Remote, set a password and let other devices connect. It is off at first, and then only this PC
can reach it. The same addresses as the Mac app's (`/api/status`, `/api/command` and so on) work for other controllers.

For musicians and speakers, add `/stage` to the address, such as `http://192.168.1.5:57133/stage`. It shows the words now
and next, the section, notes, running timers, the time and stage messages, as large as fits the phone or tablet. It has no
buttons, but it uses the remote's password, so anyone who has that can also open the remote. Set the phone to keep its
screen on. The Mac app doesn't have this page.

## Control it from lighting and sound equipment

Turn on OSC or plain text under Remote. They are off at first. With OSC, the address is the command: `/next`, `/clear/all`, `/look/Service`,
`/macro/Walk-in`, or `/slide` with a number. Use `_` or `%20` for a space. Plain text uses the same commands in
words, one on each line: `next`, `look Service`, `slide 3`. Over TCP each is answered `OK` or `ERR unknown command`.

None of these has a password, so other equipment is heard only when its address is listed, which is stricter than the
Mac app. Triggers set up in the Mac app for OSC and text work too.

To send the other way, add a Send OSC or Send text step to a macro or a slide. Text goes over TCP, UDP or RossTalk. It can fire a lighting cue when a slide goes up.
A Send a web request step does the same for anything controlled by a web address. Redirects aren't followed.

## Connect a service planner

A church with the HCOG service planner can have its published services appear here, with the songs written there. Put
`presenter.php` next to the planner's `api.php`, then in Edit choose Connect under Service planner and give the planner's
address and sync key. They are kept on that PC only, so the app stands alone everywhere else. The planner is only read, and
ProPresenter can keep using it too. Readings come in as slides only in the King James Version or when the library has them;
pictures, videos and PowerPoints come in as names.

Once connected, the songs of the copy the planner keeps of a ProPresenter library come over by themselves, and new ones
every ten minutes. One already here by name is left as it is, and one deleted here doesn't come back. Import > From the
planner's copy brings in all of it again, with its playlists. A song picked by name in the planner gets the planner's own
words when the planner has a song of that name.

## What comes over from ProPresenter

Import brings in songs and readings with their groups, arrangements, notes and chords; services; and themes, each
template slide as a theme of its own with its words' look and box, its color and a picture that fills the screen. A
song's pictures and colored boxes stay behind its words, and so does its background media when the file is on this PC.
A picture that isn't on this PC yet keeps its place in the library's Media folder, and appears once the planner's copy
brings it (Service Sync copies the pictures of ProPresenter's Media folder, not its videos). Pictures that only part of a
theme slide shows, such as a lower third's bar, come with the songs that use them rather than with the theme.

## Follow ProPresenter or another computer

ProPresenter can run the room while this app shows the same song and slide on other screens. Switch to Edit and choose
Follow. The song must be in this library too, and Enable Network must be on in ProPresenter's settings. It
is off at first, and only reads from ProPresenter.

A second computer running this app can follow the first in the same way. It needs the first one's remote turned on, open
to other computers, and its password. This is set for each PC and not in the library. The Mac app doesn't have it.

## Updates

An installed copy looks for a new version a little after it opens, then every 6 hours, in the downloads folder of
the church's planner server (`<planner>/downloads/latest.json`; without a planner, the church's own server). When
one is there, an **Update to …** button appears at the bottom right. Pressing it downloads the installer, checks its
size and SHA-256, closes the app, installs the new version and opens it again. Songs, services and settings stay.
Nothing is downloaded until the button is pressed, and a copy run from a build folder never looks.

New versions are put there with `scripts\publish-updates.ps1` in the hcog-ai-mix repo, after raising `<Version>` in
`HCOGPresenter.csproj` and building with `Setup\make.ps1`.

## Backups

Slides and settings are copied every day to `Backups` in the library, and the newest 30 copies are kept. Media is not
copied. To put one back, switch to Edit and choose Backups. This also works when `show.json` is damaged.

## Test it

    HCOGPresenter.exe --selftest <empty folder>

It uses a throwaway library in that folder and writes `report.txt` and pictures of the screens there.
Video and music playback and real display outputs need checking by hand.

## Not in the Windows version yet

- Setup and Stream modes, streaming and recording
- NDI, DeckLink, camera and window capture, canvases and screen shaping
- MIDI and RossTalk control, an editor for triggers, the HTTP catalog and the presentation API
- Following the band (Churchfront Tracks), and the Claude connector
- Some kinds of playlist item when importing from ProPresenter (the import lists any it leaves out)
- An arrangement builder (a song plays in the order of an arrangement it already has)
- Adding, duplicating or removing screens, looks and themes (the ones that are there can be edited), and choosing the
  usual slide and media transitions (each slide can have its own)
- Choosing a presentation's type, such as announcements or a message, and each type's theme
- Renaming, duplicating and deleting services, service folders, and collections
- Trimming, cropping and flipping media
- Slides from PDFs and folders of pictures, and library bundles to share
- Show mode's view of every screen at once
- Importing from Keynote, SongSelect, ChordPro, OpenLyrics and Planning Center
- An overlay editor, and macro steps that send MIDI
- Chords, the band's playback and other screens on the stage display
- Videos inside a slide and video theme backgrounds (a placeholder shows instead)
- The sound mixer and choice of sound output, finding missing media, moving the library, and the changes list
