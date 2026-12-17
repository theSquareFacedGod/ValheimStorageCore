# Draft replies (not posted)

## Issue #1 – Chinese IME input in search

Thanks for the report! The search box was a custom text box that never asked Windows to switch the input method on, so
Pinyin could not work there. This is fixed in 1.2.1: the input method turns on while the search box is
active, the text you are still typing is shown until you pick the characters, and Enter/Backspace go to the input method
while it is open. The search already matches item names in your game language, so Chinese item names will be found.

I tested it with Microsoft Pinyin (typing `mutou` and picking 木头 filters the list). If something still looks wrong for you
(for example another input method, or characters showing as empty boxes), please tell me here, ideally with a screenshot.

## Issue #2 – Translations and SeneaL UI

Thanks! Two parts:

**Translations:** planned. The idea is a config option that creates a translation file for your game language in the
config folder; you fill in the texts and the mod uses them (anything not translated stays English). Item and station
names are already translated by Valheim itself. A built-in machine translation won't be added: it would make the mod
much bigger and the results are usually poor, while a translation file can be shared by the community.

**SeneaL UI:** could you tell me what exactly goes wrong when both mods are used? For example:
- does SeneaL UI's crafting window or build menu show the wrong material counts (items in the core's chests missing)?
- does crafting or building from the core's chests not work at all?
- or is it the look of the Storage Core window next to SeneaL UI's style?

Your SeneaL UI version and a `LogOutput.log` (from `BepInEx` in your profile folder) after trying it would help a lot.
