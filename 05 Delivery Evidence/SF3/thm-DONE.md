# THM: dark and high-contrast pass over the SF2B and SF3 screens (20 Dec 2026)

Branch `claude/thm` (from `claude/sf3` 31fe57a2). Presentation only: new sheet `03 Prototype/src/styles/z-themefix.css` (tokens and role variables, no hex, no font-size, no !important), one added class (`dgs-date` in `OwnerDigest.tsx`), test `tests/stream-sf3-themefix.mjs` (9 tests). `y-scrfix.css`, `mobile-money.css` and `themes.css` are untouched (no colour role was missing, so `themes.mjs` was not needed).
Checks through the lock: `tsc --noEmit` clean, `npm run build` OK, `npm test` **3757/3757** (base 3748, +9), 4 processes.

## How it was measured
Built page of the SF3 head (a copy of the sf3 worktree's `dist`, served read-only on a spare port, stopped afterwards), Playwright Chromium, signed in as the Owner, fictional demo data. Theme set by `data-theme` on `<html>` (light / dark / hc), text size by `--hcc-text` (1.0 / 1.3), after the colour transitions finished. A script read every visible text node and computed its colour against the composited background of its ancestors (4.5:1, 3:1 for large text), checked the borders of inputs and selects (3:1), looked for light backgrounds in dark, clipped text (overflow hidden, 1.3 only), page scroll width, and on the phone every control under 48 px (all shown theme runs, light only for sizes). Focus ring and placeholder colours were sampled in light, dark and hc. Final re-measure on the final build (dist of the head that passed the gate) for the fixed screens.
"Clean" = no finding in dark@1, dark@1.3, hc@1, hc@1.3 (phone: also light@1 and light@1.3).

## Screens
| Screen | Desktop 1366 | Phone 360 | Phone 412 | Result |
|---|---|---|---|---|
| Folio with split bill (A, B, routing editor, cap field, moved charge with "Moved to folio B") | clean | clean | clean (sheets) | PASS; T-6 spacing fixed |
| Split bill dialog / phone Who-pays card | clean (also with error note) | clean | clean | PASS (checkbox inputs 13 px wide sit inside 48 px rows) |
| Move-charge dialog | clean | clean | not run | PASS |
| Two company folios, folio C and D | folio B only (see not looked at) | | | PASS for B |
| Meal-plan picker | clean | clean | clean | PASS |
| Payment type correction (dialog, folio after) | clean | clean (sheet) | not run | PASS |
| Correction approval list | clean (empty: the Owner approves in the same step) | n/a | n/a | PASS for what showed |
| Payment type corrections report (Report library) | **text 2.96:1 dark, 1.14:1 hc** on the selected row label | not run | not run | T-7 fixed, re-measured clean |
| Paid late check-out / upgrade dialog | clean | **kind buttons 41 px** | clean after fix | T-5 fixed |
| Rate back-test page and phone cards | clean | **link 44 px** | clean after fix | T-1 fixed |
| Complimentary stay: request, approved note, revoke dialog | clean | clean (request sheet) | not run | PASS |
| QR survey cards sheet | clean | not run | not run | PASS |
| Guest survey page (closed and open) | clean | clean | clean | PASS |
| Owner digest (cards below 900 px) | clean | **date picker 25 px** | same | T-2 fixed |
| Customer merge: list, pair, "Not the same person" | clean | clean | not run | PASS |
| Close day (blockers, preflight) | clean | clean | not run | PASS; override dialog not opened |
| System health, backup rows | clean | clean | not run | PASS |
| Night-audit panel (Post room nights) | clean | not run | not run | PASS |
| No-show list | clean | not run | not run | PASS |
| Kitchen display | clean | **chips 34 px** | clean after fix | T-4 fixed |
| PM calendar | clean | **day cells 44 wide, Book 44** | clean after fix | T-3 fixed |
| Advances held (Cashier shift) | clean | clean | not run | PASS |
| Master configuration (new switches, editor dialog) | clean | not run | not run | PASS |
Text 1.3 was run on every row above in dark and hc (and light on the phone). Sideways scroll: none at 360 or 412 on any page that was opened (document scroll width equals the window).

## Defects
| # | Where | What | Status |
|---|---|---|---|
| T-1 | Rate back-test, phone | "Rate settings are also in Master configuration" link 44 px (`mobile.css` `.m-shell .text-btn` wins over the 48 px rule in `m-config.css`) | fixed, 48 px at 360 and 412, text 1.0 and 1.3 |
| T-2 | Owner digest, phone | business-date picker 25 px high | fixed (class `dgs-date`), 48 px |
| T-3 | PM calendar, phone | day cells 44 px wide, "Book" 44 px high | fixed: cells 48 px min (the strip already scrolls inside its panel), Book 48 px |
| T-4 | Kitchen display, phone | outlet / station chips 34 px | fixed, 48 px |
| T-5 | Upgrade / late check-out sheet, phone | the two kind buttons 41 px | fixed, 48 px |
| T-6 | Folio lines (all themes) | "Correct" and "Move" touch and read as one word | fixed, 12 px apart (measured 12) |
| T-7 | Report library (all themes) | selected row's type label ("money") kept the muted ink on the primary fill: 2.96:1 dark, 1.14:1 hc | fixed (`.rpt-item.on small` follows `--on-primary`), no text finding on re-measure |
| T-8 | Customers page, phone | search box 24 px high | left: older page outside the listed screens |
| T-9 | Reports page, phone, text 1.3 | the "Export CSV" button and report tabs run past the shell edge (clipped) | left: History summary page, not a listed screen; needs its own look |
| T-10 | App chrome at text 1.3 | breadcrumb and the "Business date" line are cut with an ellipsis; the collapsible footnotes are cut by design ("more") | left: global chrome, same in light, not theme related |
| T-11 | Demo pill on the phone bar | 33 x 48 px | left: known, existing chrome |
| T-12 | Dark theme, plain secondary buttons | border about 2.2:1 against the surface (3:1 asked for control borders); the button text carries the meaning and the focus ring is 8.7:1 | left: a global design decision for every `.btn`, not specific to these screens; recorded for the owner |
| T-13 | Split bill dialog | Open-a-folio form starts with Room ticked and disabled when Room is already routed, so folio C cannot be opened without first moving B's routing; the refusal is shown, no data harm | left: logic, not presentation |

Not defects (checker noise): the phone avatar "S" (white circle drawn by a pseudo element), the PM calendar "+" (transparent until hover), print previews (light by rule).
Dark and high contrast: no hard-coded light surface, no text below AA, no vanished border or focus ring was found on any screen opened apart from T-7. High contrast is white with black ink and its borders are strong.

## Not looked at, and why
- Folios C and D, and the group-member split: only A and B were built (the form refused a third folio, T-13).
- The payment-correction request seen by a second person (the approval list stayed empty because the Owner approves at once); other roles (needs a sign-in as another user).
- Close day override dialog, the report of payment corrections with data rows (the row list showed, not its detail table), the survey score buttons in their selected state, a complimentary stay after the night audit.
- 412 px for the sheets that were clean at 360 only partly (listed "not run").
- Tablet widths, phone landscape, Android font scale, a real device or the APK, server mode.
- The home page of the Reports hub on a phone at text 1.3 beyond T-9.

## Screenshots (cited)
`thm/folio-split-dark-1366.png` (folio B dark, desktop) · `thm/report-library-hc-1366.png` (selected report row after T-7, high contrast) · `thm/calendar-phone-360-dark-1.3.png` (PM calendar after T-3) · `thm/kitchen-phone-360-hc.png` (chips after T-4) · `thm/upgrade-sheet-phone-360.png` (after T-5).
