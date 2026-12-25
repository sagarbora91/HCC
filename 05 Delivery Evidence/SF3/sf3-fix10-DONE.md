# Fix round 10 (branch `claude/fix10`, from `515c4f32`)

Code head `b549a135`; this report is the commit after it. Nothing merged or pushed to `main` or `claude/sf3`. No full `npm test` (the gate does that), no emulator.

## Points

| # | What was wrong | What changed | Tests | State |
|---|---|---|---|---|
| 1 D32-2 | Move / extend tabs 32 px high on the phone | 48 px (`styles/y-scrfix.css`) | `sync-zz-fix10` | Done, measured |
| 2 D32-3 | PM calendar occurrences 27-46 px, month arrows 45 px | 48 px (`PmCalendar.tsx`, `.pmc-arrow`) | `sync-zz-fix10` | Done, measured |
| 3 D32-4 | Wake-up banner Done / Snooze 29 px | 48 px | `sync-zz-fix10` | Done, measured on sample markup |
| 4 D32-5 | Tablet 600, text 1.3: footer "More" cut off | The row-count text wraps; the note keeps room for "More" | measured only | Done, measured |
| 5 D32-6 | Toast "Dismiss message" 28x18 | 48x48 on touch and narrow screens | `sync-zz-fix10` | Done, measured |
| 6 D32-7 | Favourite stars 44 px wide | 48 px (`rpt-hub.css`) | `sync-zz-fix10` | Done, measured |
| 7 D32-8 | Report basis named a "5-paise band" | Both sides now say: "a rate slab whose taxable value, CGST or SGST differs from HCC's by more than 5 paise needs a written reason and is confirmed by the Owner only." The rule is unchanged, see Open 1 | `sync-zz-fix10`; server paper and reporting tests | Done |
| 8 | Paper form: focus ring covered the label | The ring is drawn inside the field. A wider label gap was tried first and did nothing on the phone (a more specific rule holds it at 2 px) | `sync-zz-fix10` | Done, measured |
| 9 | A move with a discount showed the approver Rs 1,100 for Rs 1,000 less Rs 100 | The stored and shown amount is the net; the discount is named; desktop and phone; server read sends the discount line ids | `sync-zz-fix10` (2), `SplitFolioMoveSqlTests` | Done |
| 10 | Server let "charge the company" on a free night go over the limit | The company check now runs for this move too; nothing saved, an approval stays Pending | `Sf3CompStayTests` | Done |
| 11 | An in-house rate increase was not checked against the company limit | Checked on both sides (rate change, approval, room move, extension with a new rate), only when the rise takes the company over; exactly at the limit passes; a lower rate always passes | `sync-zz-fix10` (app), `Fix10CompanyRateTests` (4, SQL) | Done |
| 12 | Capped folio B, group member: the rest of an unposted night was missing from the block company's figure | Real (test failed first: 66,400 before the night posted, 68,500 after). Folio A now counts the rest (`sfFolioExposure`) | `sync-zz-fix10` | Done (app) |
| 13 | Server counts group members' unposted nights | Moved by the orchestrator to `claude/grplimit` | - | Not built here |

## Behaviour to know

- Point 9: the amount of a move drives no approval cap or role check on either side (Manager or Owner decides every line move), so showing the net loosens nothing.
- Point 11: on an extension only the rate rise is judged. The server writes the added nights at the agreed rate first, then reads the "before" figure.
- Point 11, app: split stays are checked by the same helper (`grpRiseWatch`), because a rise on unposted nights adds no folio line.
- `CompanyCredit.cs` and `SqlCompanyCreditStore.cs` gained only new blocks (`BilledAsync`, `WatchAsync`); no existing line changed.
- `sync-zz-fix9`: one test title changed ("not checked on either side" was stale). Its assertion is the same: a free stay adds no room money.

## Measured (browser, fix10's built file, not an emulator)

| Item | Width | Result |
|---|---|---|
| Move / extend tabs | 360 | 58x48, 80x48, 63x48 |
| PM calendar arrows | 360, 412, 600 (tablet layout) | 48x48 |
| PM calendar occurrences | 360, 412 | 48 px high or more |
| Wake-up banner buttons (sample markup with the app's classes, no real wake-up) | 360 | 68x48, 128x48 |
| Guests & folios footer, text 1.3 | 600x904 (tablet layout) | "More" at x 510-567 of 600 |
| Toast dismiss | 360, 600 | 48x48 |
| Report library stars | 600 (tablet layout) | 128 stars, 48x48 |
| Paper form focused field | 360 | ring inside the field, label clear |

The phone version of the report library showed no favourite stars. The first measurements were thrown away: the preview server `hcc-prototype` served the main checkout, not this worktree.

## Checks

| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm run build` | built |
| Touched and near prototype files (13) | 280 passed, 0 failed; `stream-fit` run again after the last commit: pass |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings, 0 errors |
| Integration (`Fix10`, `Sf3CompStay`, `Fix9`) | 22 / 22 |
| `Hcc.Stays.Tests` (`Stay`) | 116 / 116 |
| `Hcc.Billing.Tests` (`SplitFolio`) | 59 / 59 |
| `Hcc.Groups.Tests` (`CompanyCredit`, `Fix9`) | 13 / 13 |
| `Hcc.Invoices.Tests` (`PaperReports`) | 10 / 10 |
| `Hcc.Reporting.Tests` | 267 / 267 |
| Line endings | `git diff --shortstat` equal with and without `--ignore-cr-at-eol` |

Seen failing without the fix: the app tests of points 11 and 12. The other new tests were not run against the old code.

## Open

1. The 5-paise slab band is still enforced, although DEC-330 says whole-rupee rounding replaces it: `Hcc.Domain/Invoices/PaperInvoiceRules.cs` (lines 20, 222, 260-271), `PaperInvoiceService.cs` (171, 233), `domain/streams/paper-invoice.ts` (14, 160), `handlers/paper-invoice.ts` (123-125, 157, 198). Owner to decide.
2. A stay extension at the same rate raises a company's exposure and is checked on neither side (older).
3. Server: a member of a company-billed master is covered by the point 11 check only once `claude/grplimit` counts their unposted nights. The joint test (rate rise of a group member, capped folio B) is for the merged code. The server count must also include the rest of a capped night (point 12).
4. The value of a stopped free stay at two rates is unchanged, as agreed.
5. Seen while measuring: the phone search's "Close search" button is 44x44.
