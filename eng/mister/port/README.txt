Waddamburo for MiSTer
=====================

The Pinedra core it draws with is in this package: nothing else needs to be installed.

1. Unpack the zip on a PC, not on the MiSTer, and copy its games and Scripts folders to the root of the card (into the
   ones there).
2. In MiSTer's menu: Scripts, waddamburo_setup. Once is enough. It starts Waddamburo's launcher at every boot and adds
   Waddamburo to the menu, under Other.
3. Pick Waddamburo.

Songs: TJA charts go into games/waddamburo/usrdir/custom_songs, a folder for each song.

Taiko no Tatsujin Green is not needed and not included. With your own copy, its data folder goes to
games/waddamburo/usrdir/data. Settings, General, Frontend then switches between its screens and Waddamburo's own.

The ARM runs at 1000 MHz while the game does, an overclock. If your board freezes with it, make a file debug.env in
games/waddamburo with this line:

export PND_CPU_MHZ=800

An update: copy the new package's folders over the old ones. Settings, scores and songs are in usrdir and stay. The game
does not update itself on the MiSTer.

To take it out of the menu and off the boot, over ssh: /media/fat/Scripts/waddamburo_setup.sh --off

The licences are in the licenses folder. The core is Pinedra's (GPL-3.0), its driver LGPL-3.0, both unchanged; their
source is at https://github.com/catallo/pinedra-gpu.
