# SF3 scrfix: four small phone-screen defects (20 Dec 2026)

Branch `claude/scrfix` (from `claude/sf3` 9a92bca2). Prototype only: no server code, migration, command, money logic or npm package.
Screenshots: `05 Delivery Evidence/SF3/scrfix/` (folio-*, digest-*; widths 360 / 412 / 800, text 1.0 / 1.3, light / dark).
Checks: `npx tsc --noEmit` clean; `npm run build` OK; `npm test` **3748/3748** in 4 processes (base 3744 + 4 new); line endings: `git diff --shortstat` equals `--ignore-cr-at-eol`.
Measured with Playwright (Chromium), `getBoundingClientRect` after `--hcc-text` and `data-theme` were set on `<html>`. "sw" in the page = document scrollWidth, always below the window width (no sideways scroll).

## 1. D27-1 folio action bar (phone)
- Wrong: three `nowrap` buttons forced into one row (`flex:1 1 0; min-width:0`), so "Record payment" was cut at text 1.3 ("Record paymen").
- Changed: `src/styles/y-scrfix.css`. The bar may wrap, a button never gets narrower than its text (`min-width:max-content`). The base rules in `mobile-money.css` are untouched (the CT-A test pins that file to its original; see below). Text size not changed.
- Measured after (all widths, light and dark; no button flagged as clipped):
  - 360 px, 1.0: Record payment 178x48, Add charge 115x48, More 303x48 (two rows).
  - 360 px, 1.3: Record payment 303x49 (own row), Add charge 176x49, More 118x49.
  - 412 px, 1.0: 170x48 / 110x48 / 65x48 in one row; 412 px, 1.3: 209x49 / 137x49 / More 356x49 on the next row.
- Before: reported clipped "Record paymen" at Android font scale 1.3 (ph-19-textsize13-folio); I did not re-measure the old build.

## 2. F11 Owner digest table (phone)
- Wrong: `.table-wrap table{min-width:550px}` made the table 550 px in a 327 px panel.
- Changed: `OwnerDigest.tsx` gives the table `className="dgs-table"`; `y-scrfix.css` shows its rows as stacked cards below 900 px (label over value, `min-width:0`, `white-space:normal` because a nowrap cell still pushed 372 px at text 1.3).
- Measured after: table 312 in panel 312 at 360, 364 in 364 at 412, 757 in 757 at 800; panel scrollWidth equals clientWidth at text 1.0 and 1.3, both themes. Before: 550 in 327.

## 3. "Split bill" link
- Wrong: desktop used `text-btn` (about 11 px bare link).
- Changed: `src/features/folio/Split.tsx`: desktop `btn small-btn`; phone already `btn`.
- Measured: desktop 800 px: Split bill 58x29 (1.0) / 69x31 (1.3), a real button. Phone: 88x48 (1.0), 106x51 (1.3) at 360 and 412. Before: 87x44 phone (report O27-1), bare 11 px link on desktop.

## 4. Phone controls under 48 px (`y-scrfix.css`, `mm-inline-btn`)
| Control | Before | After | How |
|---|---|---|---|
| Make complimentary | 172x40 | 176x48 (1.0), 222x48 (1.3), measured | `.cs-note .btn` min-height 48 |
| Split bill | 87x44 | 88x48 measured | `.sf-bar .btn` min-height 48 |
| "Request correction" / other `mm-inline-btn` text buttons on the folio | 44 | 48 measured (Request correction 156x48) | `.mm-inline-btn` min-height 48 |
| Renew this card (QR cards) | 144x38 | rule added, NOT measured | `.qs-renew` min-height 48 |
| Propose again | 132x38 | rule added, NOT measured | `.cmx-pending .btn` min-height 48 |
| Toast close | 28x18 | rule added, NOT measured | `.m-toast.toast button` 48x48 with negative margins so the toast bar does not grow |
Left alone: the desktop-only folio text links (Add charge, Receipt, Refund, Correct payment type in `features/folio/modals.tsx`): the task asked for phone targets and the Split bill / complimentary links only; the phone shows other markup. Other desktop `text-btn` 11 px links (admin matrix, closing checks, assistant flags) were not touched.

## Tests (all in `tests/stream-sf3-scrfix.mjs`, 4 new, all pass)
`[SF3-SCRFIX] D27-1 ...`, `F11 ...`, `Split bill is a button ...`, `O27-1 ...` (CSS and markup rule checks, tokens only, no hex).
Allow-list: no FIT allow-list entry needed. CT-A (`stream-css-tokens-a`) pins `mobile-money.css` to its first version, so my first attempt (edit in place) failed it; the fix is in the new sheet `y-scrfix.css` and `mobile-money.css` is unchanged.

## NOT checked
- Renew this card, Propose again and the toast close in a browser (rules and tests only; the QR card page and the Owner "Marked as different people" list were not opened).
- Desktop folio footer, any dialog other than the In-house folio of Ananya Rao (booking HCC-1041), a split stay's sf-bar text, the folio "More" sheet and other folio sheets at 48 px.
- Real Android device / emulator / APK (not allowed here), Tab S7, text size via Android font scale (here: the `--hcc-text` property, same variable the app uses).
- Theme switching done by setting `data-theme` on `<html>`, not through the Appearance page; high-contrast theme not looked at.
- Digest at 800 px is in card layout too (the media rule is below 900 px, the page's own narrow breakpoint); the desktop table above 900 px was not re-shot.
- 360 px with the page's own scrollbar: Playwright's window shows a 15 px scrollbar, so scrollWidth reads 345; there is no overflow.
- Server tests not run (no server change).
