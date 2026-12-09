Alerts 0.1.0  -  for Melvor Idle 2 (requires Melvor Mod Loader 0.2.0 or later; tested on game 0.11.8)
==============================================================================================

By weeks. A desktop notification when something happens in the game, so you can do something else
while it runs. Open the window with F4 (or from the loader's Mods menu, F1) while a
character is open.


ALERTS
------
- A skill reaches a level
- The bank has at least ... of an item
- The bank is down to ... of an item (0 = none left)
- Gain ... of an item (counted from the moment you add the alert)
- Use up ... of an item (everything that leaves the bank: used in a recipe, eaten, sold, equipped)
- Nothing is running any more (out of materials, the game's own stop condition, a lost fight)

Each alert goes off once, or every time ("Every time"). An alert goes off when its
condition becomes true, not while it simply stays true: one that is already met when
you add it waits until it is not. Alerts are kept per character and also count what
happens during offline progress: it goes off when you come back.


HOW ALERTS SHOW
---------------
- Desktop notification:
    Linux and Steam Deck: the desktop's own notifications (KDE Plasma, GNOME, XFCE,
      Cinnamon, dunst, mako, swaync, ...), through the standard freedesktop service.
    Windows: a Windows notification (toast) with the system sound.
- In-game banner, top right by default (or top centre, top left or bottom left next to
  the menu, or bottom centre above the status bar). It stays 5 seconds (or 10 s to
  1 minute, or until you click it) and fades out. You choose both in the window.
- Flashing taskbar entry.
Each can be switched off in the window. "Send a test alert" shows all three.


FILES
-----
mods/Alerts/Alerts.dll                 the mod
mods/Alerts/Tmds.DBus.Protocol.dll     talks to the Linux desktop's notifications (MIT license,
                                       see THIRD-PARTY-NOTICES.txt)
mods/Alerts/THIRD-PARTY-NOTICES.txt    the library's license
mods/Alerts/alerts.json                your alerts and choices (made by the mod)
Delete the folder to remove the mod.
