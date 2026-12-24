# Group members' agreed nights count towards the company's credit limit (server) — DEC-335

Branch `claude/grplimit` from `515c4f32`. No migration, no schema bump.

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
- Old tests changed because they asserted the old rule (master = routed lines only): `CompanyCreditSqlTests` (routing case: refusal now at creation; reroute refusal kept and one more added), `GroupsHttpTests` (refusal at `CreateGroup`), `GroupSplitFolioSqlTests` (6: master Rs 12,600), `Fix9BlockMemberRevokeSqlTests` (a revoke now raises the figure by the two nights).

## Open points

1. **The server does not check the revoke of a block member's free stay.** It now raises the company's figure and is accepted; the app refuses it (D32-10). `StayComplimentaryService.cs` belongs to `fix10` and was not edited. It checks only the reservation's own company; it also needs the group master's company (`ICompanyCreditGuard.BlockCompanyAsync`, plus attached members).
2. Rate changes (`StayRateCommands.cs`, fix10), stay extensions and meal-plan changes of a group member are not checked against the group's company. Not verified beyond reading the guard call sites.
3. App differences, not copied and not changed: the app counts the whole member stay (extras and meal plans the guest pays), takes guest payments off it, and has no routing or master receipts. So the app shows more than the server when guests pay extras, and less when a guest paid at the desk towards a night the master will carry.
4. A group master with no company account: a member billed to its own company still counts whole, as before.
5. The night audit and room-night posting are never stopped by the limit (unchanged).
