# Group members' agreed nights count towards the company's credit limit (server) — DEC-335

Branch `claude/grplimit` from `515c4f32`, with `claude/fix10` at `d1578eab` merged in (merge commit `28da8224`), then the Opus audit fixes (`a6722cf9`, `40f2a67e`, `dd5b3c4e`). No migration, no schema bump.

## Rule

For an open group master billed to a company account, the company's exposure holds:

- the master share of posted lines, routed or not yet routed (the routing rules and member overrides decide);
- the master share of each live member's agreed nights not yet posted: night + GST at the agreed night's rate; meal-plan lines follow the `extras` route (the route the posted plan line takes, also for a bundled plan, which still moves the night to the slab of rate + add-on);
- plus attrition, less master receipts, never below zero.

Not counted: complimentary nights, cancelled / no-show / departed members (departed: only lines already routed), posted nights. On a split member only folio A reaches the master, plus the part of a night above a capped company folio. What the master does not carry is counted for the member's own company account, if it has one, less what the guest paid.

A night reversed and not re-posted now brings neither room nor meal plan (tn2 audit finding 5).

## Worked example

Block of two rooms billed to a company, 3 nights at Rs 2,000 + 5 %, first night posted:

| | Before | After |
|---|---|---|
| Exposure at group creation | Rs 0 | Rs 12,600 (2 x 3 x Rs 2,100) |
| Limit Rs 12,599.99 | accepted; refused later at routing or check-out | group creation refused, needs Rs 12,600 |
| Limit Rs 12,600 | | accepted; routing and posting move nothing |

## Two things beyond the agreed nights (for the audit)

**1. Posted lines not yet routed to the master count now.** A member's night posted at Rs 2,000 + Rs 100 GST, not yet routed by `ApplyGroupRouting`: before, the company's figure did not have it (Rs 0 for that night); now it has Rs 2,100 as soon as the routing rules send it to the master. The app has no routing step and always counted it.

**2. Four commands can now be refused by the credit limit.**

| Command (server) | Example | App |
|---|---|---|
| `CreateGroup` with a company | block of 2 rooms x 3 nights x Rs 2,100 = Rs 12,600; limit Rs 12,599.99: refused | No separate master: creating the block is never refused; the rooming list is (`GRP_ROOMING`) |
| `SetGroupRouting` | company has Rs 1,000 headroom; a rule change sends a Rs 2,100 night from guest to master: refused | The app has no routing: nothing to refuse |
| `AttachGroupMember` | headroom Rs 1,000; attaching a member with 2 x Rs 2,100 = Rs 4,200 unposted: refused | The app has no attach: nothing to refuse |
| `CreateReservation` as a block pickup | headroom Rs 4,000; a 2-night pickup at Rs 2,100 = Rs 4,200: refused | Refuses too, at `GRP_ROOMING` (nights at block rates + GST; meal plans not included) |

## Opus audit (verdict FIX at 28da8224)

| Point | State |
|---|---|
| F1 company credit after a transfer | Fixed. Only the master share still in the folio balance (posted less transferred) is taken out of "used"; unposted nights are not in the balance |
| F2 member's own company | Fixed. Routing, attach, detach and reroute watch the master's company and the own companies of the affected members, locked in id order (one query) |
| F3 rise on another item | Fixed. A change needs the larger of its item and the whole rise. Amending dates and the complimentary revoke watch every company that carries the stay |
| F4 correction line with no reversed line | Fixed. It always goes to the guest side, also when it names a routed line (N3) |
| F5 app: block member billed to another company | Fixed in the app: the block company gets the room, the own company the rest less guest payments (`groups.ts` `sfStayExposureFor`; the same share in `handlers/folio.ts` and `reservations.ts`, the latter as leftovers2 `2056c2b0`). The F1 case does not reproduce in the app (no master transfer there); its test passes with and without the change |
| F6 prepaying company, rooms already picked up | Rule unchanged. The server refusal says the order that works (limit 0 only); the app has no group master command |
| F7 lock order on move and extend | Fixed. The test reproduced the held nights (lock time-out) before the fix |
| F8 GST queries per meal-plan night | Not changed, listed below |

Order for a company that pays in advance: create the group master, take the deposit, then pick up the rooms. For rooms already picked up the Owner raises the limit until the deposit is taken.

## Opus re-check (PASS WITH NOTES at c88e6e8e)

| Point | State |
|---|---|
| N1 company statement | Fixed. Statement and receivable use one filter (`grpCreditOwedBy`). The other readers of `grpCompanyBookings` count by `sfStayExposureFor` |
| N2 app date change | Fixed. `CHANGE_DATES` uses `grpRiseWatch`, so the block company is checked too |
| N3 credit note | Dead branch removed (the column is not loaded, on purpose). The rule is pinned by a test; it passed before, as it describes what the code already did |
| N4 revoke lock order | Fixed. The stay, then every company in id order, before the folio check |
| N5 prepayment text | Added only when the reason is `CREDIT_LIMIT`. No other reason can be produced there, so no test |

## Merge with fix10

One text conflict, `Hcc.Application/Groups/CompanyCredit.cs`: both sides added members to the two interfaces and the service; all kept. `SqlCompanyCreditStore.cs` merged by itself. `BilledSql` already returned every company under the merged rules (payers of live company folios, the member's own company without one, the master's company), in company-id order, and `WatchAsync` judges each once; only its comment was corrected. A rate change does not check a company twice (folio companies of the posting guard are excluded, the rest deduplicated). A block pickup billed to another company than the master now locks both in company-id order; group create, routing and attach lock one company only.

Joint tests: `Dec335GroupRateTests` (4: rate rise of a member; capped folio B, Rs 3,000 with cap Rs 2,500 = Rs 525 a night at the master; the same with a bundled plan, Rs 7,400 + Rs 200 = 18 %, Rs 5,782 a night; member billed to its own company). `stream-company-credit.mjs` has the app twins of the first two. App and server place the bundled plan of a capped night the same way (the master carries the rest of the night at the bundled slab, the plan stays with the room folio).

## Where the limit is checked now

The existing guards read the same figure. Routing posted lines no longer raises it, so DEC-076 checks were added where the commitment is made: `CreateGroup` with a company, `AttachGroupMember`, `SetGroupRouting`, and `CreateReservation` as a pickup of such a block (`ReservationService`). `RerouteGroupCharge` still refuses a move to the master beyond the limit. A company credit of a member billed to the same company as its master takes its own master share out of "used", so the balance is not counted twice.

## Other readers

| Reader | Change needed |
|---|---|
| `CompanyQueries` (credit picture), counter bills, split folio, billing company credit, complimentary revoke | No: they call `CompanyCredit` |
| `SqlCompanyStore.cs` | No: company accounts and limit requests only |
| `SqlMoneyReportSource.cs` | No: receivables and ageing from posted credit, not exposure |
| `MeasDailyReportsA.cs` (high balance) | No: one stay's folio balance against the limit, not exposure |

## Tests

- New `GroupNightExposureSqlTests` (11 cases). All 11 fail with the old `src`.
- Prototype `stream-company-credit.mjs`: parity (Rs 12,600) and the 7,500 slab on both sides (Rs 17,936 and Rs 15,750). The app is unchanged, so these pass without the server change; the server twins are in the class above.
- Old tests changed because they asserted the old rule (master = routed lines only): `CompanyCreditSqlTests` (routing case: refusal now at creation; reroute refusal kept and one more added), `GroupsHttpTests` (refusal at `CreateGroup`), `GroupSplitFolioSqlTests` (6: master Rs 12,600), `Fix9BlockMemberRevokeSqlTests` (stopping a block member's free stay now checks the block company: refused one paisa under the two nights, accepted at them; before the audit fix it passed).
- Audit fix tests: new cases for F1-F4 and F6 in `GroupNightExposureSqlTests` (19 in all), F3 and F7 in `Dec335GroupRateTests`, two app cases in `stream-company-credit.mjs`. F1-F5 and F7 tests failed before their fix (except the app F1 case, which the app never had).

## Checks after the re-check fixes (24 Dec 2026)

- `dotnet build Hcc.slnx -warnaserror`: 0 warnings, 0 errors.
- Groups 83 of 83; Integration (Dec335, Sf3CompStay, Fix9FreeNight, Fix10Company) 31 of 31.
- At `dd5b3c4e` also passed: Billing 182, Stays 116, Inventory 46, Counter 114, Accounting 332, Reporting 267, Closing 120, Hall 38.
- `npx tsc --noEmit` clean; selected prototype tests 460 of 460. The N1, N2 and N4 tests failed before their fix.
- Not run: the full `npm test`, the full server run and no gate; no browser or emulator.

## Open points

**Owner questions, older than this change**

1. Extension without a higher rate, and a meal-plan change, of a group member are not checked against the group's company. Read from the guard call sites, not tested.
2. For a block member with no company of their own (or billed to the block company) the app counts the whole stay, including extras and meal plans the guest pays (Rs 1,180 laundry: app counts it, server Rs 0), and takes guest payments off it. The app has no routing or master receipts.

**Owner question, new**

3. A credit note that names a line routed to the master stays on the guest side. How should such a credit reach the company?

**Other**

4. F8: every exposure read runs 1-2 GST queries per unposted meal-plan night. Loading the GST master once needs a change to `IGstRateResolver` or a caching store; not small.
5. A group master with no company account: a member billed to its own company still counts whole, as before.
6. A bill correction on a member's invoice: its correction lines count on the guest side while the original lines keep their route. Read from the code, not tested.
7. The night audit and room-night posting are never stopped by the limit (unchanged).
