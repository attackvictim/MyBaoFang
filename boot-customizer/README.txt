UV-5RM Boot Customizer
======================

Puts your own start-up picture and start-up tune on a UV-5RM running the custom
firmware. Nothing else on the radio is changed.

Run: dist\UV5RM-BootCustomizer.exe  (needs the .NET 8 Desktop Runtime, already on this PC)

BEFORE YOU START
  - Radio ON, at its normal main screen. NOT flash mode (that's the black screen you
    get by holding the side buttons). If the program says "flash mode", turn the radio
    off and on again without touching the side buttons.
  - Programming cable plugged in firmly. Pick its COM port at the top (Refresh if you
    plugged it in after opening the program).

BOOT PICTURE
  1. Open picture...  (PNG, JPG, BMP, GIF, or a 160x128 .rgb565 radio logo)
  2. Choose how it fits the 160 x 128 screen. The preview shows the radio's real colours.
  3. Upload picture to radio. It erases the old picture, writes the new one and reads it
     back to check. About half a minute.

BOOT TUNE
  - Pick a preset and press "Load preset", or type your own.
  - Notes are a letter, an optional # (sharp) or b (flat), and an octave:
    E5, F#4, Bb5. The radio can play A2 up to F6. R is a rest (silence).
  - Add :length in steps of 30 ms. E5:4 = 120 ms (the default), E5:10 = 300 ms.
  - Up to 48 steps in total; rests count as steps.
  - Lines starting with // are notes to yourself and are ignored.
  - "Play on PC" lets you hear it first (same pitches the radio uses).
  - "Upload tune to radio" backs up the radio's settings, writes only the tune,
    and reads it back to check.

Example:  C5:4 R:1 E5:4 R:1 G5:4 R:1 C6:10

  - "Import ringtone (RTTTL)" turns an old Nokia-style ringtone, like
    Chime:d=8,o=5,b=140:c,e,g,4c6  into a boot tune. It moves the tune into the radio's
    range if needed and cuts it at 48 steps (it tells you if it did).
  - "Open tune" / "Save tune" keep tunes as small .txt files.
  - "Read tune from radio" shows the tune that's on the radio now.

READING FROM THE RADIO
  "Read picture from radio" and "Read tune from radio" only read; nothing is changed.
  "Save picture" stores the picture as a PNG or a .rgb565 radio logo.

SETTINGS TAB
  1. "Read settings from radio".
  2. Change what you want (TXINH, squelch, beep, side keys, backlight, ...).
     Names in brackets are what the radio's own SETTINGS menu calls them.
  3. "Write changes to radio" lists your changes and asks before writing. Only the
     settings you changed are written; the old settings are backed up first.
  The transmit band plan (FLOCK) is shown but can only be changed on the radio itself.

BACKUP & RESTORE TAB
  "Copy one radio to another" gives a second radio the exact same setup:
    1. Plug in the radio to copy FROM (on, main screen) and click OK. It's read.
    2. Unplug it, plug in the radio to copy TO (on, main screen) and click OK.
  The second radio's current contents are backed up first, then it gets the first
  radio's channels, VFO, settings (boot tune, Band modes, TXINH, side keys, ...),
  DTMF contacts, FM presets, boot picture and add-on apps. Each part is read back
  to check it.

  What stays different on purpose: each radio's factory calibration (transmit
  power, squelch and battery readings are tuned per radio) and its TEXT message
  history. Every backup still saves the radio's calibration as calibration.bin,
  for safekeeping only: it is never written to any radio. Keep one backup of each
  radio somewhere safe, named so you know which radio it came from. The radio has no way to copy its own DTMF ID or which channel was last
  selected, so those stay as they were.

  "Back up radio to file" saves the same things into one .uv5rm file (under a
  minute). "Restore backup to radio" writes a saved file back; you pick which parts.
  Channels are always restored all at once (the radio erases them in blocks of 128),
  so restoring channels replaces the whole channel list. Backups made with the
  earlier version have no apps in them; everything else still restores.

After an upload the radio restarts. Switch it off and on to see/hear the result.

BACKUPS
  Each upload that touches settings saves the radio's old settings first, in the
  "backups" folder next to the program (settings_COMx_date_time.bin). Restores save a
  full before_restore_COMx_date_time.uv5rm there too.
