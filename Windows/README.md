# HCOG Presenter for Windows

A Windows version of Churchfront Screens, written in C# and WPF. It is based on the Mac app in this repository
(Apache 2.0, see `LICENSE` and `NOTICE`) and keeps its library in the same file format.

## Run it

Needs Windows 10 or 11 and the [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0). From this folder:

    dotnet run -c Release

The library is in `Documents\HCOG Presenter`. Set `CUESCREENS_LIBRARY` to use another folder.
No screen has an output at first: choose a display for each one under Screens.

## Test it

    HCOGPresenter.exe --selftest <empty folder>

It uses a throwaway library in that folder and writes `report.txt` and pictures of the screens there.
Video and music playback and real display outputs need checking by hand.

## Not in the Windows version yet

- Setup and Stream modes, streaming and recording
- NDI, DeckLink, camera and window capture, canvases and screen shaping
- MIDI, OSC, RossTalk, TCP/UDP and HTTP control, the web remote and the presentation API
- Following ProPresenter or the band, Director sync, and the Claude connector
- Some kinds of playlist item when importing from ProPresenter (the import lists any it leaves out)
- Importing from Keynote, SongSelect, ChordPro, OpenLyrics and Planning Center
- Editors for macros, stage layouts, overlays and messages, and for what a slide does when it goes live
- Chords on the stage display, text build animations, glow, gradient and line box effects, scrolling text and lower third designs
- Videos inside a slide and video theme backgrounds (a placeholder shows instead)
- Audio playlists, backups, the changes list and customizing Show mode
