# KiwiSDR Accessible

A screen-reader friendly Windows program for listening to [KiwiSDR](http://kiwisdr.com) shortwave receivers around the world.

It is one file, `KiwiAccessible.exe`. Copy it to any Windows 10 or 11 PC (64-bit) and run it. Nothing else needs installing: it uses .NET Framework 4.8, which comes with Windows.

**Download:** get `KiwiAccessible.exe` from the [latest release](https://github.com/Mega1X/accessiblekiwisdr/releases/latest).

## Receivers

The receiver list is gathered from every public KiwiSDR directory that can be read without a browser, and merged so each receiver appears once:

- **kiwisdr.com's public list**, through rx.linkfanel.net (the data behind map.kiwisdr.com), updated every few minutes.
- **Receiverbook** (receiverbook.de).
- **rx.skywavelinux.com**: an older copy of the kiwisdr.com list, which adds receivers that have dropped off it, plus Web-888 receivers. Receivers known only from this copy are marked "from an older list".

That is about 1,400 receivers. Each line in the list reads: name, location, free channels, antenna, signal-to-noise score, and distance if you have set your location. Emoji, flags and symbols in receiver names are removed so a screen reader doesn't read them out.

The list can be sorted by country, town, name, most free channels, best signal-to-noise or distance from you. Sorting by country puts the country at the start of each line, for example "Canada: VA3XA HF SDR, Ottawa...". Typing a country in the search box, such as `germany`, finds every receiver there, even ones whose owner wrote only the town.

Owners describe their location in their own words, so the program works out the country itself. If the location text names a country, in English, in its own language or as a short form such as UK, USA or NZ, that country is used. Otherwise the receiver's position is looked up in built-in country borders. Receivers with neither go at the end under "Unknown".

Every KiwiSDR owner decides whether programs other than the receiver's own web page may connect, and how many. Receivers that allow none are left out of the list. If a receiver turns the program away, it says so and leaves that receiver out from then on.

## Speech

- **NVDA:** announcements are spoken through NVDA directly. The NVDA Controller Client is built into the program.
- **JAWS:** announcements go through JAWS's own interface.
- **Other screen readers, such as Narrator:** announcements are sent as standard Windows notifications.

Everything that is announced also goes into the History box.

## The main window

Tab moves through:

1. **Command:** type commands, for example `9580`, `9.58`, `usb 14200`, `31m`, `v70` or `s`. Enter on an empty box repeats the last command. Up and Down go back through earlier commands.
2. **Read-only fields:** Frequency (with mode, filter and band), Signal (S units and dBm), Receiver (name, channels in use, time limit) and Connection.
3. **Controls:** Volume slider, Play or Stop button, Mode, Filter width, Tuning step and Band lists, and AGC, Noise blanker and Noise reduction tick boxes.
4. **History:** everything that was said, in order.

Alt plus a letter jumps to a control:

| Key | Control |
| --- | --- |
| Alt+C | Command |
| Alt+V | Volume |
| Alt+P | Play or stop |
| Alt+O | Mode |
| Alt+W | Filter width |
| Alt+S | Tuning step |
| Alt+B | Band |
| Alt+G | AGC |
| Alt+L | Noise blanker |
| Alt+R | Noise reduction |
| Alt+Y | History |

Every action is also in the menu bar. Press Alt or F10 to reach it. The menus are File, Tuning, Mode, Audio, Information, Receiver, Announcements and Help.

## Main shortcut keys

| Keys | Action |
| --- | --- |
| Ctrl+O | Choose a receiver |
| Ctrl+Shift+O | Favourite receivers |
| Ctrl+F | Type a frequency |
| Alt+Page Up / Alt+Page Down | Tune up or down one step |
| Alt+Shift+Page Up / Alt+Shift+Page Down | Tune a tenth of a step |
| Ctrl+Page Up / Ctrl+Page Down | Next or previous band |
| Ctrl+D | Bookmark this frequency |
| Ctrl+B | Bookmarks |
| Ctrl+Shift+M | Next mode: AM, SAM, LSB, USB, CW, FM |
| Ctrl+Period / Ctrl+Comma | Wider or narrower filter |
| Ctrl+P | Play or stop. Stopping disconnects, freeing the channel |
| Ctrl+Plus / Ctrl+Minus | Volume up or down |
| Ctrl+M | Mute or unmute |
| Ctrl+L | Audio level |
| Ctrl+R | Record or stop recording |
| Ctrl+1 to Ctrl+5 | Status, signal, receiver information, time limit, other listeners |
| Ctrl+W | Signal watch, every 2 seconds |
| Ctrl+G | AGC on or off |
| Ctrl+Shift+G | Manual gain |
| Ctrl+Shift+B / Ctrl+Shift+N | Noise blanker / noise reduction |
| Ctrl+K | I'm still listening (resets an inactivity timer) |
| Ctrl+Shift+A | All announcements off, or back on |
| F1 | Typed commands |
| Ctrl+Q | Exit |

In the receiver list: type to search, Down arrow moves to the list, Enter connects, Space shows details, Ctrl+F adds or removes a favourite. In bookmarks: Enter tunes, Delete removes, F2 renames.

## Frequencies

Numbers from 30 up are kHz; numbers below 30 are MHz. So `9580` and `9.58` both tune to 9580 kHz. Add `k` to force kHz (`15k`) or `m` to force MHz. A band name on its own, such as `31m`, `49m` or `20m`, goes to that band.

You can tune while not connected: the program keeps the frequency and uses it when you connect. Each tuning announcement then ends with "not connected", or "still connecting" while a connection is starting.

## Time limits

Many receivers disconnect listeners who don't tune for a while, or limit each person's time per day. The program warns five minutes and one minute before an inactivity timeout. Tuning, or pressing Ctrl+K, resets the timer. Ctrl+4 says how much time is left.

## Recording

Ctrl+R records what you hear (before the volume control) as a WAV file in `Music\KiwiSDR recordings`. Recordings keep the receiver's own sample rate, about 12 kHz, so an hour is about 86 MB.

## Global shortcuts

Global shortcuts work while you are in another program. They are off at first; turn them on in the File menu.

| Keys | Action |
| --- | --- |
| Ctrl+Alt+P | Play or stop |
| Ctrl+Alt+S | Status |
| Ctrl+Alt+G | Signal |
| Ctrl+Alt+K | I'm still listening |
| Ctrl+Alt+Page Up / Ctrl+Alt+Page Down | Tune up or down one step |
| Ctrl+Alt+Home / Ctrl+Alt+End | Volume up or down |
| Ctrl+Alt+F | Bring the window to the front |

## Starting options

```
KiwiAccessible.exe --url host:8073   connect straight to a receiver
KiwiAccessible.exe --freq 9580       start on a frequency
KiwiAccessible.exe --mode usb        start in a mode
KiwiAccessible.exe --no-resume       open the receiver list instead of reconnecting
KiwiAccessible.exe --quiet           start with announcements off
KiwiAccessible.exe --debug           write the receiver's messages to the history
```

## Settings

Settings, bookmarks and favourites are saved in `%APPDATA%\KiwiSDR Accessible\settings.json`.

## Building

1. Install the .NET SDK, version 8 or later.
2. Run:

   ```
   dotnet build -c Release
   ```

   The program is `bin\Release\net48\KiwiAccessible.exe`. The NAudio and NVDA libraries are stored inside it.

Self-tests: `KiwiAccessible.exe --selftest parse out.txt` checks the number, name and band handling. `KiwiAccessible.exe --selftest directory out.txt` loads every receiver directory and summarises them. `KiwiAccessible.exe --selftest countries out.txt` shows how each receiver's country was found.

## Credits and licence

- **KiwiSDR** by John Seamons: the receiver protocol follows [kiwiclient](https://github.com/jks-prv/kiwiclient) and the [KiwiSDR](https://github.com/jks-prv/KiwiSDR) server and web client.
- **Country borders:** [Natural Earth](https://www.naturalearthdata.com) 1:50m countries (public domain), converted by `tools/ne2bin.py` into `data/countries.bin.gz`.
- **Receiver lists:** kiwisdr.com, rx.linkfanel.net (dyatlov map maker by Pierre Ynard), receiverbook.de and rx.skywavelinux.com.
- **NAudio:** audio output (MIT licence).
- **NVDA Controller Client:** speech through NVDA, by NV Access (LGPL 2.1). Its licence is in `native/`.

This program was developed by Hassan Singer with Claude, an AI assistant made by Anthropic.

This program is free software under the GNU General Public License, version 3. See [LICENSE](LICENSE).

It is provided as is, without warranty of any kind. You use it at your own risk.
