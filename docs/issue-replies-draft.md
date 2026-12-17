# Draft replies (not posted)

## Issue #1 – Chinese IME input in search

Thanks for the report! The search box was a custom text box that never asked Windows to switch the input method on, so
Pinyin could not work there. This is fixed in 1.3.0: the input method turns on while the search box is
active, the text you are still typing is shown until you pick the characters, and Enter/Backspace go to the input method
while it is open. The search already matches item names in your game language, so Chinese item names will be found.

I tested it with Microsoft Pinyin (typing `mutou` and picking 木头 filters the list). If something still looks wrong for you
(for example another input method, or characters showing as empty boxes), please tell me here, ideally with a screenshot.

## Issue #2 – Translations and SeneaL UI

Thanks! Two parts:

**Translations:** done in 1.3.0. The mod now ships German, Simplified Chinese, Russian and Spanish besides English; it
follows your game language, and there is a language button at the top of the core window. For any other language (or
to fix a text) set `WriteTranslationFile = true` in `StorageCore.cfg`: the mod writes
`BepInEx/config/StorageCore.translation.<Language>.yaml`, and the texts you change there are used (anything you leave
out stays as built in). Item and station names are translated by Valheim itself. If you translate it into your
language, feel free to post the file here and I can include it.

**SeneaL UI:** could you tell me what exactly goes wrong when both mods are used? For example:
- does SeneaL UI's crafting window or build menu show the wrong material counts (items in the core's chests missing)?
- does crafting or building from the core's chests not work at all?
- or is it the look of the Storage Core window next to SeneaL UI's style?

Your SeneaL UI version and a `LogOutput.log` (from `BepInEx` in your profile folder) after trying it would help a lot.
