# Fix round 10: done (24-25 December 2026)

Started by lane `fix10` (branch `claude/fix10`, head `d1578eab`); the audit corrections F1-F7 were finished on `claude/grplimit` from `claude/sf3` `b8641ffb`. No migration.

## Part A: phone and wording defects of APK v32 (`2fcc878a`, `1dfe6180`)

**Part A was NOT measured in a browser, on an emulator or on a device.** The tests read the source (style rules and words); the sizes are to be measured on the next APK.

| Defect | Change |
|---|---|
| D32-2 Move / extend stay tabs 32 px high | 48 px (`y-scrfix.css`) |
| D32-3 PM calendar occurrences and month arrows under 48 px | 48 px (`PmCalendar.tsx`, `y-scrfix.css`) |
| D32-4 wake-up banner Done / Snooze 29 px | 48 px |
| D32-5 list footer "More" cut off at 600 px, text 1.3 | the row count wraps and the note keeps its button |
| D32-6 toast dismiss 28 x 18 | 48 px on touch and narrow screens |
| D32-7 report favourite stars 44 px wide | 48 px (`rpt-hub.css`) |
| D32-8 rounding report still said "5-paise band" | the basis words say what the code enforces, the same on both sides |
| Paper form focus ring over the label | room under the label (see F3) |

## Points 9-12

| Point | Rule | Commit |
|---|---|---|
| 9 | A charge moved with its discount shows the approver the net amount and names the discount (app and server) | `79ac2bb6`, `6d3c15ca` |
| 10 | "Charge the company" for a free night is refused beyond the company limit, on the server too (changes the DEC-328 default "never refused") | `78569290` |
| 11 | An in-house rate increase is held to the limit of every company that carries the stay: rate change, approval, room move, extension. No override | `ed068502`, `d1578eab` |
| 12 | The rest of an unposted night that a cap on another folio does not cover counts for the block company before the night posts, as after | `ed068502` |

## Audit corrections

| Point | State |
|---|---|
| F1 rise "from the next night" counted tonight on folio A | Fixed in the app: lines are stamped with their folio before the check. Also with a meal plan |
| F2 check ran before the new guest count | Fixed in the app. The server already set the count first; a test pins it |
| F3 paper form focus ring on the phone | `y-paper.css`: the label gap is 6 px upright (was 2) and sideways (was 0). Not measured, see below |
| F4 lock order on the server | Fixed: the stay, then every company in id order, before the folio check |
| F5 gate compared the new rate with the current one | Fixed on both sides: every rate change is watched; a real decrease passes |
| F6 company folio owners in the app's watch | Fixed for a rate change only: they are left to the split-folio check (its wording), which now also runs when the change adds no line. Room move, extension and date change are unchanged |
| F7 DEC-328 text | Dated line added |

F3, sideways at 360 x 640 (screen 640 x 360), reasoned from the style rules, **not measured**: app bar 56, top padding 4, heading with gap about 28 and action bar about 57 leave about 215 px for the form. A field is about 76 px with the 6 px gap (label about 22, gap 6, control 48). The largest sections of the invoice and receipt forms are two rows and a note, or the line stepper and one row, at most about 190 px. A longer section scrolls inside the form body, as before. Measure it on the next APK, with the focus ring visible.

## Tests

- App: `sync-zz-fix10.mjs` gained the F1 (two), F2, F3, F5, F6 cases and two cases with nights already posted. F1, F2, F3, F5 and F6 failed before their fix.
- Server: `Dec335GroupRateTests` gained F2, F4, F5 and a block member with the room on a company folio B. F4 and F5 failed before the fix; the F2 and folio B cases passed already.

## Not done (next round)

Limit checks when guests are added, at an extension at the same rate and at a meal-plan change.

## Checks
