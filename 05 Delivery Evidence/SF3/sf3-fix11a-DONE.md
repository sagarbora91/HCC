# SF3 fix round 11, lane A: company limit on every rise of a stay (DEC-336)

Branch `claude/fix11a`, cut from `3f0ff5e8`. Commits `e0adf077` (server), `b1479eca` (app), `84c7deba` (audit fixes), `0dc77fd1` (re-check N1–N3), then the report golden; the server parity test, register row and this report are in the commits between. No database change (migration 4992 not used). Posted figures are unchanged.

## What changed

**Rule (both sides).** A change that adds guests, extends a stay or changes the meal plan is checked against the limit of every company that carries the stay. Refused only when the company's figure rises and ends above its limit; exactly at the limit passes; no override; nothing is saved.

**Command paths**

| Path | Server | App |
|---|---|---|
| Check-in at the guest's agreed rate | no agreed rate in the check-in request | `CHECKIN` with `rate:'agreed'` (audit 3) |
| Rate change with more guests (same or lower rate) | `StayRateCommands.ApplyAsync` | `strApply` (STAY_RATE_CHANGE and its approval) |
| Extension, with or without a new rate | `StayChangeCommands` ExtendStay (checked before any night price is written) | `MOVE` |
| Meal plan change | `CatalogueCommands.SetReservationMealPlanAsync` | `CAT_PLAN_SET` |
| Booking not yet checked in (dates, guests, plan) | `ReservationService.AmendAsync` already checked (no change) | `CHANGE_DATES` already checked; `CAT_PLAN_SET` covers Held / Confirmed |
| Channel modification | refuses a party-size change; extends through `AmendAsync` (covered) | `CHN_ACCEPT` (modify), judged once on the final dates and guests (audit 4; before, a change that lowered the figure could be refused) |

No rise is possible through: the rest of check-in, room move without a new departure or higher rate, early departure, and the group commands (none changes guests, departure or plan).

**Audit points**
- App routing: for a member of a company-billed block with no company folio, split or not, the block company gets the room (of folio A) and the member's own company gets the rest less what the guest paid, floored at 0. When the two are the same company it gets both. The guest's payment never reduces the room. With a company folio on the stay, the block company gets only the room and each company folio its own figure (audit 1 and 2; the server's figures). The app has no custom routing rules, so it always uses the default ones; production screens show the server's figures.
- GST rates are read once per limit check (`IGstRateResolver.ForOneCheck()`); the next check reads them again.
- N1: a block company that also holds a folio on the stay stays in the rise watch and is judged once (server and app). Not reachable from the screens; both tests write the state directly. On the server the figure for that state counts only the company folio, before and after this change.

## Figures (tested)
- Child added on MAP, 3 nights at ₹3,000: ₹11,812.50 → ₹14,175.
- One more night at ₹2,000 + 5 %: +₹2,100 to the group's company.
- Separate plan ₹200 + 5 %, two nights: +₹420 when extras go to the company, 0 when they go to the guest.
- Laundry ₹1,000 + GST paid by a group guest with no company: adds 0 (was ₹1,180 in the app).

**Parity table** (one member, 3 nights ₹6,300, laundry ₹1,180; the same paise asserted in `stream-dec336.mjs` and `GroupExposureParitySqlTests`). Columns: block company / member's own company / company-folio payer.

| Member billed to | Split | Guest paid ₹500 | Guest paid ₹2,000 |
|---|---|---|---|
| no company | none, or guest folios | 6,300 / 0 / 0 | 6,300 / 0 / 0 |
| own company | none, or guest folios | 6,300 / 680 / 0 | 6,300 / 0 / 0 |
| block company | none, or guest folios | 6,980 / 0 / 0 | 6,300 / 0 / 0 |
| any of the three | company folio taking extras | 6,300 / 0 / 1,180 | 6,300 / 0 / 1,180 |
| no company | room to guest folio B, ₹3,000 discount on A | 0 / 0 / 0 | 0 / 0 / 0 |
| own company | the same | 0 / 4,880 / 0 | 0 / 3,380 / 0 |
| block company | the same | 4,880 / 0 / 0 | 3,380 / 0 / 0 |

## Re-check notes (N1–N3, app only)
- **N1.** Company credit on folio A of a split block member took the whole folio (room + extras − payments) out of the company's figure, which holds only the room. It now takes out exactly what the figure holds for the stay (`sfStayExposureFor`), at request, approval and checkout. Tested at the exact limit and one paisa below, with and without extras, linked to the block company or not.
- **N2.** When discounts on folio A outweigh its room, the own company's rest is now computed with the negative room amount, as the server does; the block company's figure stays floored at 0.
- **N3.** The credit note on the Groups page and the `grpExposure` comment now say how a block guest's room counts.

**Places that take a stay's or folio's figure out of a company figure** (all now use `sfStayExposureFor`, or are consistent with it):

| Place | State |
|---|---|
| `folio.ts` `companyCreditCheck` (unsplit stay) | already `sfStayExposureFor` |
| `folio.ts` `sfCompanyCreditCheck` (split stay) | fixed (N1) |
| `folio-split.ts` `sfAfterCommand` | company folios only; a company has one folio per stay, so the folio figure is its whole figure for the stay (a block company cannot open one) |
| `reservations.ts` `creditCheck`, `groups.ts` `grpRiseWatch`, `comp-stay.ts` revoke | already `sfStayExposureFor` |
| `groups.ts` `grpCreditPreview` | prototype: `sfStayExposureFor`. Production: subtracts only the server's "stay" item, not the member's master share, so for a member billed to the block company the preview is stricter than the server's command. Not changed (the client is not sent that figure) |
| `counter.ts`, rooming list, modals, pickers | add to the whole figure; nothing subtracted |

## Existing app tests changed (they asserted the old app-only rule)
The demo block GB-1 has two members with no account of their own, ₹2,000 paid each. The app used to take those payments off the company's figure; the server does not (`GroupNightExposureSqlTests`: ₹12,600). So CO-1's demo figure moves ₹70,600 → ₹74,600.
- `stream-groups.mjs`, `stream-company-credit.mjs`, `stream-company-credit-ui.mjs`: figures updated.
- "company credit beyond the remaining credit": the late laundry charge no longer raises the company's figure (asserted); the approval re-check is now exercised by lowering the limit.
- "block member billed to another company (F5)": linking the member no longer moves CO-1's figure.
- My own earlier `stream-dec336.mjs` case "billed to the block company counts whole (₹1,180)" was wrong by the server's figure; it now asserts ₹5,900 − ₹2,000 = ₹3,900.

## Report golden changed: `rpt.money.company-credit`
Found by the orchestrator's full run on the merged code. Regenerated with `node tests/rpt-golden/accept.mjs`; of 128 reports only this file changed. Same report rows for the Owner and the Accountant (FY26 scenario, state now):

| Cell (CO-1 Deccan Pharma row, per role) | Old | New | Reason |
|---|---|---|---|
| Used | ₹70,600 | ₹74,600 | Receivable ₹62,000 unchanged; open stays ₹8,600 → ₹12,600. HCC-1044 and HCC-1048 are members of block GB-1 with no account of their own: each counts its whole room, 3 × ₹2,100 = ₹6,300 (was ₹4,300 after taking off the guest's ₹2,000). The server counts ₹12,600 for the same world. |
| Remaining | ₹79,400 | ₹75,400 | Limit ₹1,50,000 less the new Used |

Unchanged: limit, status ("Within limit", about 50 % used), the other two companies, columns. The report has no totals row and the golden has no statement block. The date-basis text ("receivable plus open stays billed to it") still describes the figure. The server report computes from its own data, and no other golden or server fixture holds this report's figure. `GroupRulesGoldenTests` (server) still has a test named `…company_exposure_7060000`: it adds the two folios' own estimates (total less paid) as plain arithmetic, not the company exposure the server computes for a group member, so its name is misleading; left alone (server).

## Tests and checks
New: `03 Prototype/tests/stream-dec336.mjs` (10), `Hcc.Integration.Tests/Dec336StayRiseTests.cs` (4), `Hcc.Groups.Tests/Kernel/GstOncePerCheckTests.cs`, `Hcc.Groups.Tests/Sql/GroupExposureParitySqlTests.cs` (9 cases). The first 6 app tests fail against the `3f0ff5e8` app source; the audit's 4 tests and the corrected ₹3,900 case fail against `b1479eca`.

| Check | Result |
|---|---|
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings, 0 errors |
| `Hcc.Groups.Tests` (with the parity cases) | 93 / 93 |
| `Hcc.Stays.Tests` | 116 / 116 |
| `Hcc.Billing.Tests` | 182 / 182 |
| `Hcc.Catalogue.Tests` | 16 / 16 |
| `Hcc.Integration.Tests` (Dec33x, Fix9, Fix10, Sf2b, Sf3, F8 classes) | 141 / 141 |
| `npx tsc --noEmit` | clean |
| Prototype tests near the change (dec336, company credit, groups, guest, channel, split folio, desk and others) | 427 / 427 |
| `npm run build` | built |

After the re-check fixes (N1–N3): build with `-warnaserror` clean, parity class 12 / 12, `tsc` clean, app tests (credit, groups, dec336, folio, split, checkout, guest, channel, desk, sf3, fix, f8e) 800 / 800, `npm run build` built, `stream-rpt-engine` and the other report and golden tests 375 / 375.

Stays, Billing, Catalogue and Integration ran on the server code of `e0adf077`; the server source has not changed since. The full prototype suite ran once before the audit fixes: its only failures were the five old assertions listed above, then corrected.

## Not run
- The full gate (the orchestrator runs it).
- The new server tests against the old server source (the build lock was busy when tried).

## Known limits
- **Moving a room line, or the room route, back to folio A of a split block member raises the block company's figure with no limit check, on either side.** Confirmed by reading, not built and not tested: the app's `sfAfterCommand` checks company folios only, and the server's `SplitFolioService` calls `EnsureCreditAsync` only when the target folio's payer is a company (folio A's payer is the guest).

## Noted, not changed
- **Possible deadlock (audit 5), not reproduced.** Command transactions run at READ COMMITTED (`SqlCommandRunner`), and no setup turns on READ_COMMITTED_SNAPSHOT. A watched change locks the companies, updates its reservation row, then re-reads every live reservation of the property for the after-figure. Two such changes on stays of **different** companies hold no common lock, so each can wait on the other's updated row. SQL Server then rolls one back completely; the user sees "The database was busy. Try again." Nothing wrong is saved. This pattern was already there for amendments and rate changes; DEC-336 adds more commands to it. A safe fix means a property-wide lock taken before any write by every command that can watch, and checking the lock order of all of them: a locking change, so left for the orchestrator to decide.
- Block company that also holds a company folio on the stay (not reachable from the screens): the app adds the room share and the folio, the server counts only the folio.

## Open questions
None block this lane. Which side a credit note goes to still waits for the CA.
