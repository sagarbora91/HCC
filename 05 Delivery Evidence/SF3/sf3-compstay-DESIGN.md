# SF3 lane C1 `compstay` — design note (documents only; nothing is built)

Lane C1, wave SF3. Branch `claude/sf3-compstay`, cut from `claude/sf3` `7ae003ff`. Written 19 Dec 2026 by the Sonnet builder session.
Owner rulings in force: DEC-266 (explicit complimentary stay type with approver and reason; a room shift is a room change), MEAS answer 5 ("build with the next wave"), and **D-3 as decided by the owner on 19 Dec 2026: the contract defaults exactly** (request by anyone with billing permission; approval by a Manager or the Owner, same pattern as `SF_LINE_MOVE`; no limit in nights or value; a memo value is shown; no GST on Rs 0 lines; the GST treatment of a free supply and a possible input-tax-credit reversal is a CA point, not decided here).

**Status of this note.** Facts marked **[verified]** were read in the code on this branch. Everything else is a proposal. Section 15 lists what I could not determine from the code. **Do not build before lane B2 `lcoupg` is merged** (section 14); the note itself may be read and approved now.

---

## 0. What the code already does (read this first; it shrinks the lane)

1. **A room shift is already recorded as a room change, on both sides [verified].**
   - Prototype: `MOVE` is *overridden* by the handler in `03 Prototype/src/services/mock/handlers/guests.ts` (about lines 124–160; the `case 'MOVE'` in `services/mock/commands.ts:71` is the old M1 version and the registry takes precedence, `commands.ts:44`). The live handler closes the current `Booking.segments` entry (`{room,from,to?}`), opens a new one on the business date, marks the old room Dirty and posts a housekeeping task. The stay keeps its id, its `rate` ("agreed tariff preserved") and its nights. Nothing is posted at 0.
   - Server: `StayChangeCommands.MoveRoomAsync` (`08 Production/src/Hcc.Application/Stays/StayChangeCommands.cs:48`) re-plans the inventory nights, `ApplyMoveAsync` writes the new segment (`gst.stay_segment`), and `InsertChangeAsync` appends a `StayChangeLog` row of kind `move` (`gst.stay_change`: from room, to room, business date, rate decision, reason, principal).
   So DEC-266's second half needs **no new command and no new table**. What is missing is (a) a *named read* of the room changes ("201 → 205 on 2 Dec, by whom, why") for screens and reports, (b) a guarantee in the readers that the abandoned room is not a free night, (c) tests that pin it. This is why I propose **not** to build the brief's `STAY_ROOM_SHIFT` command (section 12 lists the contract text to correct).
2. **Nothing today decides "this stay is free" from an explicit field [verified].** The places that look for it all read a field that does not exist, or fall back to a proxy:

| Place (file, line) | What it does today |
|---|---|
| `03 Prototype/src/domain/analytics/types.ts:7` `AnStay.complimentary` | exists, never set by the live input builder (`analytics/legacy-input.ts` has no `complimentary`) |
| `analytics/legacy-zero.ts:8–22` `zeroRateComplimentary` | event if `s.complimentary \|\| zeroBill \|\| zeroRate` (`s.ratePaise===0` outside legacy rows with A2 rate-change events); category label `Complimentary` is chosen first |
| `domain/reports/meas-daily/flash.ts:43` `comps()` | counts in-house bookings that carry an untyped `complimentary` property; KPI label "Comps (pending DEC-266)" |
| `meas-daily/inventory-exceptions.ts:30–33` | lists a booking whose `complimentary` is `true` or `{approver?,reason?}`; red "Complimentary without an approver" |
| `meas-daily/night-audit.ts:28` | `meas.daily.inventory` red count comes from the row above |
| `meas-people/agent-scorecard.ts:41` | counts capture events of kind `comp` per agent |
| Server `SqlAnalyticsInputSource.cs:14` | comment: "no table carries the flag yet, so Complimentary = false" |
| Server `MeasDailyReportsB.cs:211–216` | inventory-exceptions: "Complimentary stays: none until DEC-266 adds the stay type" |
| `StayRateCommands.ChangeAsync` / `StayRateRules.Refusal` (`Hcc.Domain/Stays/StayRateRules.cs:35`) | **a stay rate of 0 is allowed today** ("whole paise (0 or more)"); `ApplyAsync` reverses the open nights and re-posts them at 0 with the **slab tax of 0** — this is how a free stay is given today, with only a free-text reason, and it is the legacy "rate changed to 0" pattern |

   The prototype readers use the **name `complimentary`** and accept an object `{approver?,reason?}`. I therefore name the new Booking field `complimentary` (an object), not the brief's `stayKind`: the existing readers light up without a rename, and `stayKind` would need a second field. (The brief's names `complimentaryBy`, `complimentaryReason`, `complimentaryAt` become members of the object.)
3. **Night posting at 0 already works mechanically [verified].** `StayRateCommands.ApplyAsync` posts `NewCharge(..., input.Rate = 0, g.Bps, LineTax = 0, ...)` and `GstChargeSnapshot` for it; `StayRateRules` accepts rate 0; the prototype `sfNightLines` (`domain/streams/folio-cap.ts:41`) returns one line when `rate<=cap`, so a Rs 0 night is never a capped pair. Whether `bill.charge` accepts amount 0 in its CHECK constraint is **not verified** (section 15), but the rate-change path proves a Rs 0 room line can be written today.
4. **Occupancy, ADR and RevPAR already treat a Rs 0 night the way we want [verified in the prototype]:** `flash.ts dayFigures` counts `occupied` from the stays, counts `charged` only for room lines with `amount>0 && !nightRestOf`, and `RevPAR = roomRev / sellable`. What is wrong is only that the *label* of the free night is a guess (`amount===0`), so a free night cannot be told from a Rs 0 night caused by a rate edit or a bug, and the report cannot show approver, reason or memo value.

---

## 1. The model in one paragraph

A stay is **complimentary** when it carries an approved, append-only *complimentary record* (who asked, who approved, reason, when, from which night). While the record is in force, every room night **not yet on a closed day** posts as a **Rs 0.00 room line with `taxBps` 0, no tax, no voucher**, carrying a **memo value** (the agreed rate that would have been charged). The stay's **agreed rate is never changed** (so CTL-01 and every "agreed rate" reader still work, and revoking restores the normal rate with no guess). A complimentary stay is **a stay with a Rs 0 room, not a stay with a rate of 0**: marking it is a request with approval; setting the rate to exactly 0 is refused with a pointer to the complimentary action. Meal plans and extras are charged normally (default, section 6). Reports count a complimentary night in **occupancy** and in a new **complimentary nights** measure, never in **nights sold**, **charged nights**, **ADR** or revenue, and show the **memo value** only as a memo.

---

## 2. Data shape

### 2.1 Prototype (`03 Prototype/src/domain/types.ts`, new optional fields in a block `// SF3-C1` … `// /SF3-C1`; no `SCHEMA` bump, no BASE / FY26 change)

```ts
// Booking
complimentary?: CompRecord;          // the record in force NOW (absent = an ordinary stay)
complimentaryLog?: CompRecord[];     // append-only history: every set and every revoke, oldest first
// Line
memo?: number;                       // paise; present only on a Rs 0 complimentary room line: the value that was not charged (never a ledger entry)
type CompRecord = {
  id:string;                         // 'CMP-<seq>'
  kind:'set'|'revoke';
  from:string;                       // first business date the record applies to (ISO)
  to?:string;                        // revoke only: the date the stay stops being complimentary (the stay's first charged night again)
  reason:string;                     // 10..200 characters
  requestedBy:string; approvedBy:string;
  requestedAt:string; approvedAt:string;   // simulated clock (s.clock)
  approvalId:string;                 // the 'stay-complimentary' approval (approvals[] row)
  memoPaise?:number;                 // set: the agreed rate x nights covered, at the time (informational; the report sums line memos)
};
```
`Booking.complimentary` is *derived state* of the log: the last `set` that has no later `revoke`. It is stored (not recomputed) because the existing readers read `b.complimentary` directly.
`AnStay` (`domain/analytics/types.ts`, block `SF3-C1`) gains optional `compApprover?`, `compReason?`, `compMemoPaise?`; `analytics/legacy-input.ts` sets `complimentary:!!b.complimentary` for live stays (this is the one missing link that makes `zeroRateComplimentary` use the explicit type).
`Approval` (`types.ts`): `kind:'stay-complimentary'`, `target` = the booking id, `meta:{command:'APPROVAL', direction:'set'|'revoke', from, scope}`; add the kind to `FOLIO_APPROVAL_KINDS` and `folioKindLabel` in `domain/streams/folio.ts:16,27` ("Complimentary stay").

**Room changes (no new stored field).** A pure helper `stayRoomChanges(b): {date,from,to,by?,reason?}[]` in a new `domain/streams/comp-stay.ts` derived from `Booking.segments` (consecutive segments with different rooms). `by`/`reason` are not in `segments`; they come from the audit log row of the `MOVE` command (`detail`, actor). If the audit log is not enough for the stay screen, the lane appends optional `Booking.roomChanges?:{date,from,to,by,reason}[]` written by the `MOVE` handler in `guests.ts` (one push; the handler already computes `from`, `cmd.room`, `s.date`, `k.uid`). Decision at build: prefer the append if the audit lookup is awkward; it is additive and optional.

### 2.2 Server (migrations 4982–4987; each idempotent; each registered with `node tools/migrations-lock.mjs --add` and a line in `Hcc.slnx`; `--accept-out-of-order "SF3 compstay: reserved range"` if refused). Schema `gst` is where the stay tables live (`gst.stay`, `gst.stay_segment`, `gst.stay_change`, `gst.stay_rate_change`) [verified]; the billing tables are `bill.*`.

| No. | Holds |
|---|---|
| **4982** `stay_complimentary_approval` | `bill.approval` CHECK `CK_approval_action` gains `'stay-complimentary'` (same drop/add idiom as 4972 with the `NOT LIKE` guard). Table `gst.stay_complimentary_request(approval_id PK→bill.approval, direction 'set'/'revoke', from_date, scope)` = what a pending approval will do (same role as `bill.receipt_method_change_request`). |
| **4983** `stay_complimentary` | The append-only record table `gst.stay_complimentary(record_id, property_id, stay_id, reservation_id, kind CHECK ('set','revoke'), from_date, to_date NULL, reason NVARCHAR(200) CHECK LEN(LTRIM(RTRIM))>=10, requested_by, approved_by, requested_utc, approved_utc, approval_id UNIQUE FK, memo_paise NULL)`, indexes `(stay_id, record_id)` and `(property_id, from_date)`, and the trigger `TR_stay_complimentary_append_only` (UPDATE/DELETE throws, as `TR_receipt_method_change_append_only`). *Current state of a stay = its latest row if `kind='set'`.* |
| **4984** `charge_memo` | `bill.charge_memo(charge_id PK→bill.charge, memo_paise > 0, record_id FK→gst.stay_complimentary)` + append-only trigger. **The memo value lives here, not as a new `bill.charge` column**: `bill.charge` is append-only and a new column means rebuilding its trigger (contract rule 4; 4961 and 4964 did) and touches the table lane B2 posts into. A side table is additive and cannot change any existing reader or golden. |
| **4985** `stay_complimentary_view` | `gst.v_stay_complimentary_now` (stay_id, record_id, from_date, reason, requested_by, approved_by, approved_utc) = latest-row-is-`set`; the readers (`SqlAnalyticsInputSource`, `MeasDailyReportsB`, `SqlStudyPackFacts`) join this view so none of them re-implements "latest row wins". |
| **4986** *(held)* | Reserved for the permission seed **only if** the build finds the ask/approve cells do not already cover the action (see 3.1). Expected: unused. |
| **4987** *(held)* | Spare (a recomputation index if `GstSpecifiedPremisesPerfTests` shows the night query slowed). Expected: unused. |

Unused numbers stay unused. There is **no migration for room changes** (section 0.1).

---

## 3. Commands, approval, refusal codes and words

### 3.1 Who may do what
- **Request**: anyone who holds the billing permission the stay's charge commands need (prototype `req('billing')`; server: the permission `MoveFolioCharge` / `PostCharge` ask — read at build, it must be the same cell as `SF_LINE_MOVE`). No new permission (D-3). Housekeeping, maintenance and supervisor never see hotel money (DEC-061), so they never get the action.
- **Approve**: a Manager or the Owner, tested as lane B1 tests it — the approval cell must allow with amount 0 (`pcApproves` prototype `authorize(s,uid,'PERM-APR-001',{amount:0})`; server `ApprovesAsync` → `BillingPermissions.ApprovalDecide = "PERM-APR-001"`) — so a role narrowed to *Request* or *Deny* does not approve, and a Manager's Rs 1,000 discount limit does not apply. (`SF_LINE_MOVE` in the prototype tests the role name; the effect is identical with default roles and the B1 form is stricter and matches the server. Use the B1 form on both sides.)
- **No limit in nights or value** (D-3).

### 3.2 Commands (prototype → server → sync)

| Prototype command | Server command (`Hcc.Application/Stays/StayComplimentaryService.cs`, new file; an `ILfApprovalHandler` like `PaymentTypeCorrectionService`) | Notes |
|---|---|---|
| `STAY_COMPLIMENTARY {id, reason, scope?}` | `MarkStayComplimentary` | `scope` = the three values of `StayRateScopes` (`next`, `today-next` = "tonight and later" **(default)**, `all` = every open night). New handler file `services/mock/handlers/comp-stay.ts`. |
| `STAY_COMPLIMENTARY_REVOKE {id, reason, scope?}` | `RevokeStayComplimentary` | same shape |
| `APPROVAL {id, approve}` (existing) | `DecideApproval` → the handler's `DecideAsync` | one new `kind==='stay-complimentary'` branch in `services/mock/handlers/folio.ts` next to `line-move` (~line 412) and B1's `payment-type`; `GetApproval`/`LfApprovalDecisions` registry on the server |

### 3.3 The flow
1. Request (`req('billing')`, `open()` = the business day must be open, `x=b()`). All rules in `compCheck` run **at the request and again at the approval** (the stay may have changed), exactly as `pcCheck` / `sfMoveCheck` do.
2. If the requester **holds the approval right** (Manager or Owner): the approval record is written already `Executed`, `approver = requester`, and the change is applied in the same command (same pattern as `SF_LINE_MOVE`, `PAYMENT_TYPE_CORRECT`; the server cannot record `decided_by = requested_by` because of `CK_approval_sod_decide`, so it leaves `decided_by` empty and stores `approved_by` on the record, as `PaymentTypeCorrectionService.CorrectAsync` does).
3. Otherwise a `Pending` approval (kind/action `stay-complimentary`, amount = the memo value of the nights it covers, expiry `folioExpiresAt(s.clock)` = 24 h) is filed. **While it is pending the stay posts nights at the normal rate** (nothing is free until approved). A Manager or the Owner decides it from the existing approvals list; a requester can never decide their own request (server `PERM-SOD-001` text "You cannot decide your own request (PERM-SOD-001)." re-used word for word).
4. **Approved** → the record is appended (`set` or `revoke`) and the open nights are re-posted (section 5). **Rejected** (or expired after 24 h) → nothing changes: nothing is posted, no record is written, the approval row keeps the status `Rejected` / `Expired` with the approver's words. The request cannot be silently re-used; a new request is a new approval. A pending request on a stay is shown on the stay ("Complimentary stay requested, waiting for approval") and in the night-audit exceptions after one night.

### 3.4 Refusal codes and the exact words (same `details.reason` code and same text on both sides; pin them word for word in tests, as `PC_*` are)

| Code | Error code | Words |
|---|---|---|
| `COMP_REASON` | VALIDATION | `Give the reason for the complimentary stay (10 to 200 characters).` |
| `COMP_STATUS` | INVALID_TRANSITION | `Only a confirmed or in-house stay can be made complimentary. For a stay that has left, raise a credit note.` |
| `COMP_ALREADY` | INVALID_TRANSITION | `This stay is already complimentary.` |
| `COMP_NOT_MARKED` | INVALID_TRANSITION | `This stay is not complimentary.` |
| `COMP_PENDING` | INVALID_TRANSITION | `A complimentary request for this stay is already waiting for approval.` |
| `COMP_APPROVER` | FORBIDDEN | `A complimentary stay is approved by a Manager or the Owner.` |
| `COMP_INVOICED` | INVALID_TRANSITION | `A tax invoice has already been issued for this stay. Raise a credit note instead.` |
| `COMP_NO_NIGHTS` | INVALID_TRANSITION | `There is no open night left to change. The nights already on a closed day keep what was charged.` |
| `COMP_USE_COMPLIMENTARY` | VALIDATION | `A free stay is not a rate of ₹0. Use “Make complimentary” (reason and approval).` — raised by `STAY_RATE_CHANGE` / `ChangeStayRate` **and** by `MOVE` / `MoveRoom` / `ExtendStay` when they carry a new rate of exactly 0 (see Q1). |
| `COMP_BILL_CORRECTION` | INVALID_TRANSITION | `This night was complimentary. Its approval is the record: revoke the complimentary stay first, or raise a credit note for any extra charge.` — raised by the Owner's room-rate bill correction (`BillCorrectionService`) on a Rs 0 complimentary night. |
| *existing* `DAY_CLOSED` | — | the business day must be open (`open()`); text unchanged |
| *existing* `SF_COMPANY_FOLIO`/`D7` | — | not raised: a complimentary night never posts to a company folio (section 7.1) |

Same-step and pending messages follow the SF_LINE_MOVE style: `<id> · complimentary stay requested · APR-n · a Manager or the Owner approves it`.

### 3.5 When the mark can be set and unset

| Moment | Allowed? | What happens |
|---|---|---|
| **At booking** (status `Confirmed`, no nights) | yes | the record is stored with `from = arrival`; nothing is posted yet; every night posts at 0 when its night comes |
| **At check-in** | yes (same as above) | check-in does not change |
| **Mid-stay, nights not yet posted** (the business date's night is posted at day close, `NIGHT_POST` / `ClosingService`) | yes | scope `today-next` (default): tonight and later nights post at 0 |
| **Mid-stay, tonight's night already posted, not invoiced** | yes | the posted night is reversed and re-posted at 0 in the same atomic command (section 5.2) |
| **Nights on a closed business day** | never changed | they keep what was charged (their day is closed and may be in a filed GST month); this is `StayRateRules`' own rule (`Closed`); to change one, the Owner reopens the day (DEC-077) and uses the credit-note route |
| **After a tax invoice exists** (a split folio can be invoiced before check-out) | refused `COMP_INVOICED` | exactly the rule of `SF_LINE_MOVE` (`SF_MOVE_INVOICED`) |
| **After check-out** (`Departed`) | refused `COMP_STATUS` | credit note is the tool |
| **Revoke before the first night is posted** | yes | the record becomes a `revoke` row; nothing to re-post; nights post at the agreed rate again |
| **Revoke mid-stay** | yes, same approval | nights from the scope date post at the agreed rate with GST at the dated slab; Rs 0 nights already posted stay Rs 0 (they were approved) unless the request chose scope `all` |
| **Revoke after check-out** | refused `COMP_STATUS` | |

---

## 4. Already-posted nights: mark, reject, revoke

- **Marked mid-stay.** `compApply` calls the re-post plan of the stay-rate feature (prototype `strPlan` / `strApply` in the stay-rate handler and `domain/streams/stay-rate`; server `StayRateRules.RepostPlan` + the loop of `StayRateCommands.ApplyAsync`) **with a new amount of 0 and a memo**, but **does not call `rates.SetReservationAsync`**: the reservation's rate is not touched. For each open night in scope: a reversal (`ChargeKind.Correction`, dated the business date, `ReversesChargeId = original`, same `taxBps`, negated amount and tax, `ReversalGstAsync`), then a new room line dated the night at Rs 0.00, `taxBps` 0, memo = the original line's amount. If the night was a capped pair (SF2B `cap`), both halves are reversed with their reversals (as `ApplyAsync` does with `restOld`) and the new night is one Rs 0 line on folio A. Meal-plan lines are **not** touched (section 6). In the prototype the whole command is one `execute` call, so it is atomic; on the server it is one `runner.RunAsync` transaction.
- **Why I do not simply call `ChangeStayRate` with 0:** it would overwrite the agreed rate, lose the memo value, set a rate that CTL-01 then reads as "agreed rate 0", and be indistinguishable in the reports from the legacy zero-rate edit.
- **Rejected / expired.** Nothing was ever applied. No reversal, no record. The stay stays an ordinary stay.
- **Stops being complimentary (revoke).** Section 3.5. The new lines post at the agreed rate (`gstForRoomNight` / `gst.RoomNightAsync` on the **night's full tariff**, which for a capped night is the pair sum, never a part), cut again by the cap in force (`sfNightLines` / `SplitFolioRules.CutNight`). A Rs 0 comp line that is re-posted is **reversed**, so its memo drops out of every memo sum (readers already skip reversed lines).

---

## 5. Night posting

### 5.1 What a complimentary night posts
- **Prototype**: `addNight` in `services/mock/commands.ts:36` (the single place both `NIGHT_POST` and `POST_NIGHTS` use). Appended inside a block `SF3-C1` at its start: if `compNightOf(x,date)` (the stay has a record in force whose `from <= date`) push **one** line `{id:'night:<id>:<date>', label:'Room night · <date> · Complimentary', amount:0, date, kind:'room', taxBps:0, memo:x.rate, folio:SF_PRIMARY}` and **return before** `sfNightLines` and before `catPlanNight`'s bundled-slab rewrite (the plan line itself is still posted, section 6). Memo = `x.rate` (the agreed rate at that night).
- **Server**: `BillingService.PostRoomNightAsync` (`BillingService.cs:43`). After `FindRoomNightAsync` returns nothing and `rate` is read, an appended `SF3-C1` block asks the new `IStayComplimentaryStore.InForceOnAsync(tx, reservationId, serviceDate)`; if a record is in force it inserts `NewCharge(folio A, ChargeKind.Room, date, label + " · Complimentary", Paise.Zero, 0, Paise.Zero, ..., ExplicitFolio: true)`, writes the GST snapshot with category `room`, `Bps 0`, rule code `COMPLIMENTARY_NIL`, inserts the `bill.charge_memo` row (memo = the night's rate), and returns the normal `ChargeResult` (so the closing run, which keys on `ChargeResult.Created`, is unchanged). It returns **before** the bundle (`bundles.BundledAddOnAsync`), the slab lookup and the cap cut.
- **No GST** on the Rs 0 line: `taxBps = 0`, tax 0, CGST 0 SGST 0 (decision D-3). Note the difference from today's Rs 0 rate edit, which snapshots the slab bps (5 %) on a Rs 0 line: the free night says honestly that no tax applies.
- **No voucher** (I5: no new ledger): see 10.7.
- **One night = one line**, so `isLiveNight`-style readers see one Rs 0 line with `memo` / a `charge_memo` row, not a pair.

### 5.2 Meal plans and extras (default proposed)
**Default: a complimentary stay is the room only. A meal plan and every extra are charged normally.**
- Why: DEC-266 and the brief say "the room"; the legacy problem was the room being zero; a meal plan or a laundry bill is a different supply with its own revenue (restaurant 5 %, services 18 %), and charging them by default keeps the free gesture to the amount the approver actually approved (a reason like "owner's guest" is about the room). A hotel that also gives meals free would otherwise lose track of Rs the approver never saw. The approver sees the memo value of the **room** only.
- The plan line keeps posting through `catPlanNight` / `PostMealPlanNights`. For a **bundled** plan (MA-11: composite supply, room the principal supply, slab of room + meals) there is no room price to bundle with: the default is that on a complimentary stay a bundled plan is posted **as a stand-alone food line** (`gstForFood` / the restaurant slab) — a CA point (13.3). The room line carries no slab change.
- Alternative the owner may want (Q2): "room and meal plan free" — one extra scope word on the request (`include:'room'|'room-meals'`), plan line also at 0 with its memo. Not built by default.
- **Extras and charges** (`CHARGE`, POS room posting, laundry, minibar, upsell, late check-out): unchanged; they follow the folio routes (`sfRouteTarget` / server routes) like any stay.
- **Deposits / advances**: unchanged. An advance already taken stays a deposit; at check-out the balance is negative and the existing refund / return-deposit rule applies (checkout asserts the deposit is returned first). The mark dialog shows a one-line warning if the stay has an advance or a deposit ("₹X advance is held: it must be refunded at check-out").
- **Check-out**: unchanged; the balance is only the extras (and tax on them). A stay with all lines at 0 and nothing owed checks out like any settled folio.

### 5.3 Invoice: is a Rs 0 invoice issued?
SF2B rule (SFQ-8, `SplitCheckoutPort.IssueFolioInvoicesAsync`, `FolioHasLiveLineAsync`): **a folio with at least one live posted line gets a tax invoice even when its total is 0**; a folio emptied by moves gets none. Per the brief, **keep the rule; do not special-case it.** Applied here:
- A complimentary stay posts its Rs 0 night lines on **folio A (the guest folio)** (section 7.1), so folio A has live lines and **gets a tax invoice** — with the Rs 0 room lines labelled "Complimentary" and tax 0. If extras are charged, the same invoice carries them at their own slabs (golden, section 11). If the stay is a single-folio stay, the same.
- A **company folio** never receives a complimentary line, so a company folio with no other lines issues **no** invoice (no Rs 0 invoice to a company).
- The invoice consumes a number from the series (DEC-297 numbering); this is the owner's SFQ-8 decision and I keep it. How a nil-value invoice is shown in GSTR-1 is a CA point (13.4) and a test (the nil invoice must not create a taxable row; section 9).

---

## 6. Interplay with the SF2B / SF3 features

| Feature | Rule for a complimentary stay | Where |
|---|---|---|
| **Split folio / two companies (SFQ-14)** | A complimentary night is **always a single Rs 0 line on folio A**, with `folio:SF_PRIMARY` explicit, whatever the `room` route says. No company is billed or shown a free night; each company folio's exposure, limit, D7 posting guard and invoice are unchanged. A stay whose room route points to company X: marking it complimentary routes only the room **nights** to A; every other route (extras, food…) is untouched. Revoking returns room nights to the route target. | `addNight`; `PostRoomNightAsync` |
| **Per-night cap (SF2B `cap`)** | A Rs 0 night is below any cap, so it is one line (no pair, no cap line, no rest line). `sfIsPairLine` is false for it. The cap on the folio stays in force for a later revoke. An existing capped night already posted is reversed as a **pair** by the re-post (4). | `sfNightLines`, `PostCappedNightAsync` not reached |
| **Group members** | Allowed per stay (each member is its own stay with its own mark and approval). A group block's agreed-night estimate (`GroupEstimate.Exposure`, `SqlCompanyCreditStore.FactsSql`, prototype `sfFolioExposure`) must read a complimentary night as **0** (and the unposted part as 0 from the record's `from`), else the company's exposure is overstated. A group's master folio sees only the Rs 0 lines. | exposure code owned by `cap`; see section 14 |
| **Room change vs free night (DEC-266)** | The shift keeps the stay, the agreed rate and the nights; nothing posts at 0; the room changes in `segments` / `gst.stay_segment` + `gst.stay_change`. Nights are charged at the rate of the room then occupied only if the move carries a rate decision (CTL-01 `rateDecision`), exactly as today. The **abandoned room 201 shows no free night**: a night belongs to the stay, not to the room, and every reader that attributes a night to a room must use the segment of that date (section 15 item 3 lists the one I could not confirm). A complimentary stay that shifts rooms stays complimentary (the record is on the stay). | `guests.ts MOVE`, `MoveRoomAsync` |
| **Rate change rules (CTL-01)** | The agreed rate is never overwritten by the mark. A rate change **to a positive value** on a complimentary stay is allowed (it changes the **memo value** of later nights; the nights stay Rs 0) and still judged by CTL-01 against the agreed rate. A rate change **to exactly 0** is refused `COMP_USE_COMPLIMENTARY` (Q1). | `StayRateRules.Refusal`, `strStayChangeRateRefusal` |
| **Company credit and exposure** | Rs 0 lines add nothing to `totals(...).balance`, so company-credit requests and the D7 guard see no new balance; the **unposted agreed nights** of a complimentary stay count as 0 in exposure. | as group row |
| **Discounts** | `DISCOUNT` asserts `amount <= totals(x).net`: only the extras can be discounted; the Rs 0 room can never be discounted into a negative. Unchanged code. | `commands.ts DISCOUNT` |
| **Credit notes** | A credit note against a Rs 0 line credits nothing (`gstLineRemaining` = 0; server "Nothing is left to credit"); extras are credited as today. | |
| **Bill correction (Owner, departed stay)** | A room-rate correction of a complimentary night is refused `COMP_BILL_CORRECTION`; other corrections unchanged. | `BillCorrectionService`, prototype correction handler |
| **Locked periods** | The mark/revoke posts its reversals on the **business date** (day must be open) and never edits a closed day's night; the existing lock checks (`accLockOf`, `accMonthLocked`, `accYearLockedOn`) are not needed for the nights it leaves alone, and the reversal's own day is the open day. The one lock check the lane adds: the approval day (the business date) must not be in a locked accounting day / GST month / FY (same helper and wording family as `SF_MOVE_LOCKED_PERIOD` / `PC_LOCKED_PERIOD`; code `COMP_LOCKED_PERIOD`). | |
| **Day close** | Close posts the night as 0 through the same function; `CLOSE_MEAS_EXCEPTIONS` (A3's switch) stays driven by the red rows of `meas.daily.inventory`: a complimentary stay cannot be red for "without an approver" because the approver is mandatory, so the switch is not affected; a request pending more than one night is listed as a yellow exception (informational). The closing record's room revenue is 0 for the night; occupied rooms count it. | `closing`, `ClosingService.cs:129,283` |
| **Late check-out and upgrade (lane B2)** | **Charged normally** (default, Q3): they are extras the guest asks for. B2's rule is "the GST slab of the room's tariff for the night": on a complimentary night the line amount is 0, so B2's lookup **must use the night's memo / agreed rate, not the line amount**, else an Rs 8,000 room gets the 5 % slab. This is a hook to verify and fix after B2 merges (14, 9 test 18). The waiver of B2 keeps working. | B2's helper |

---

## 7. Reports and measures, one by one

Definitions used by every reader (one helper each side):
- **complimentary night** = a live room line (not a reversal, not reversed, not a rest line) with `amount = 0` **and** a memo (prototype `Line.memo !== undefined`; server a `bill.charge_memo` row). A Rs 0 night without a memo (a legacy zero-rate edit or a rate re-post to 0) is **not** a complimentary night; it stays in the zero-rate study as today.
- **memo value** = the sum of `memo` over complimentary nights; never added to revenue, never a voucher.

| Reader (prototype / server) | Complimentary night counts as | Change needed |
|---|---|---|
| **Occupancy** (`flash.ts dayFigures.occupied`, `reportStaysOn`; server `MeasDailyReportsA.DayAsync`) | **occupied** (a room slept) | none (counted from the stays); add a test |
| **Nights sold / charged nights** (`isLiveNight` `p2-a/common.ts:26`; `analytics/legacy-input.ts:35 chargedNights`; `study-pack/management-pack.ts charged`; server `SqlStudyPackFacts.NightsSql`, `SqlAnalyticsInputSource.LiveChargeSql`) | **not sold, not charged** (they require `amount>0`; stays true) | none to the filter; **add** an `isCompNight(b,l)` helper and a separate "complimentary nights" count where a report shows nights |
| **ADR** (`flash.ts`; server flash/`DailyPackCalculator`; `SqlCustomerStore` average rate) | **excluded** from the divisor and the dividend (ADR = room revenue ÷ charged nights); a day with only complimentary nights shows ADR n/a, not 0 | none (already `charged`/`amount>0`); tests pin it |
| **RevPAR** (`flash.ts`) | rooms occupied by a comp guest are in **rooms available** and earn 0, so RevPAR is lowered; ADR is not. Stated in the report's basis note. | note only |
| **Zero-rate and complimentary study** (`legacy-zero.ts`, `study-a/zero-rate-complimentary.ts`; server `LegacyZero.cs`, `SqlAnalyticsInputSource.cs:14`) | listed in category **Complimentary**, one event per stay (the existing `evs.push` is per stay and `s.complimentary` wins the category before `zeroBill`/`zeroRate`, so a stay is never twice), with approver, reason, nights, **expected = memo value**; the legacy "rate changed to 0" counting (A2's `rateChanges`, legacy rows only) is untouched and a live comp stay never produces one (its rate is unchanged) | set `AnStay.complimentary` from the booking / the `v_stay_complimentary_now` view; `compApprover/compReason/compMemoPaise` |
| **Inventory exceptions** (`inventory-exceptions.ts:30`, `MeasDailyReportsB.cs:211`) | kind `complimentary` row with room, from–to, guest, approver, reason; add columns **nights** and **memo value** | read the explicit record; the "without an approver" red stays as a defensive check |
| **Flash** (`flash.ts:43`) | KPI "Comps" = complimentary rooms in the house that night (renamed from "Comps (pending DEC-266)" — a **label change**, the one golden-visible change; the flash test that pins the label changes minimally with owner answer 5 / DEC-266) | rename + read the record; server twin |
| **Night audit** (`night-audit.ts:28`) | the `meas.daily.inventory` count as above | none |
| **Owner digest** (server `DigestDrafts.cs` / `DigestDraftProjector`; prototype `meas-digest-wiring.ts` feeds only *red rows*) | one memo line: "Complimentary tonight: N rooms · memo value ₹X (not revenue)" shown in the Measurement block from the inventory-exceptions report | the prototype digest builder that hosts a non-red line is **not located** (section 15 item 5); the server `DigestDrafts` is the host |
| **Revenue by category / room-wise revenue / company business** (`p2-a/common.ts isLiveNight`, `rctLineColumn`; server `RoomWiseRevenueReport`, `CompanyBusinessReport`) | revenue 0 (nothing to add); room-wise gets a "complimentary nights" column; **never** the memo in a revenue total | add the column; tests pin totals |
| **GST reports / GSTR-1** (`domain/gstr1.ts`, `accounting-gst.ts`; server GST register) | a Rs 0 / 0 % line adds 0 to taxable and tax; it must **not** create a taxable row or a "0 % rate" line in the rate-wise table (a Rs 0 invoice is an issued nil-value invoice: CA point) | verify the grouping skips amount-0 lines, fix if not |
| **Trial balance / vouchers** (accounting projection) | **no voucher**: a Rs 0 night has no debit or credit; **no memo voucher** either (I5 no new ledger; a memo voucher would sit in revenue or in a contra and move the trial balance). The memo lives only in `Line.memo` / `bill.charge_memo` and the reports above. Test: trial balance and the accounting golden are identical with and without the complimentary stay's nights. | verify the room-night projection does not post a nil journal (section 15 item 4) |
| **Agent scorecard** (`agent-scorecard.ts:41`) | `comps` counts complimentary requests approved per requesting agent (from the record's `requestedBy`) | read the explicit record; today it reads capture events |
| **Study pack** (`management-pack.ts`, `catPlanReport`) | meal-plan lines on a complimentary stay count as charged (they are charged) | none |

**No double counting** — each night, once: occupancy ✔ · complimentary-nights ✔ · nights sold ✘ · charged nights ✘ · ADR ✘ · revenue 0 · memo ✔ once (a reversed Rs 0 line drops its memo because readers already skip reversed lines) · zero-rate study ✔ once per stay under "Complimentary". A stay is never both "complimentary" and "zero rate" in the study, and a room shift is never an event at all.

---

## 8. Room shift in the reports (DEC-266, second half)
- The zero-rate study derives events from stays, bills and the legacy rate-change records; a room shift creates none of them (the stay, rate and nights are unchanged). Test: golden "201 → 205" gives **no event** for room 201 and no second stay.
- Readers that group by **room** (room-wise revenue, housekeeping, occupancy by room, `gstr1.ts roomOf` joins the segments) must use **the segment of the night's date** for the room of a night. The prototype's own `staySegments(x)` is the helper; the server twin is `gst.stay_segment`. Any reader found using `b.room` (the current room) for a past night is fixed in the lane and listed in the DONE file.
- Screen: the stay shows a line "Room 201 → 205 on 2 Dec · by <user> · reason" from `stayRoomChanges(b)` / `gst.stay_change` kind `move`.

---

## 9. Golden worked by hand, and the tests that must exist

### 9.1 Golden (contract §7 C1, extended with one extra charge and a control stay)
Rates are fictional. Stay S: 3 nights from 10 Dec, agreed rate **₹3,000.00 = 300000 paise**, slab 5 % (≤ ₹7,500). A laundry charge of **₹500.00 = 50000** (service, 18 %) is posted on night 2. Control stay K in another room, same three nights, ₹2,000.00 = 200000 (5 %), no mark.
- The Manager requests "Make complimentary" on S on 10 Dec (night 1, before close), reason "owner's guest" (13 characters). Manager holds the approval cell → approved in the same step; record `set`, from 10 Dec, memo ₹9,000.00 (300000 × 3).
- Nights 1–3 at close post: **amount 0.00, taxBps 0, tax 0.00, CGST 0 SGST 0, memo 300000 each**, no voucher.
- Laundry: 50000 net, 18 % → tax 9000 (CGST 4500, SGST 4500) → line total ₹590.00.
- **Stay S folio**: net 50000, tax 9000, total **₹590.00**. Tax invoice issued (SFQ-8) with three Rs 0 room lines and the laundry line: taxable ₹500.00, tax ₹90.00, invoice total ₹590.00.
- **Per night** (night 2, S and K): occupied 2; sellable as fixture; roomRev = 0 + 200000; charged = 1 → **ADR ₹2,000.00** (not ₹1,000.00, not ₹1,333.33); RevPAR = 200000 ÷ sellable. Night 1 for S alone: charged 0 → ADR n/a. Complimentary nights per night = 1.
- Occupancy over the stay counts **3** nights for S; complimentary nights **3**; nights sold **0** for S; memo **₹9,000.00**; zero-rate study: 1 event, category Complimentary, approver Manager, reason "owner's guest", nights 3, expected ₹9,000.00.
- Revenue by category: rooms 0 for S; services 50000 + K's rooms 600000 (+tax lines as today). Trial balance and accounting golden identical to the control run in which S has no nights (apart from the laundry's own entries).
- **Variant — marked at the start of night 3** (nights 1–2 already closed): nights 1–2 stay ₹3,000.00 + 150.00 tax each, night 3 Rs 0 with memo 300000; rooms 2 × ₹3,150.00 = ₹6,300.00, laundry ₹590.00 → stay total **₹6,890.00**; complimentary nights 1; memo ₹3,000.00; `COMP_NO_NIGHTS` is not raised (night 3 is open).
- **Variant — marked after tonight's night was posted (not yet invoiced)**: night 2 posted at 300000 + 15000 tax; marking on 11 Dec after the 11 Dec close is impossible (the day is closed), so the case is "marked during 11 Dec after `NIGHT_POST` ran by hand": reversal −300000 / −15000 tax dated 11 Dec, new Rs 0 line dated the night with memo 300000; net revenue of the night 0, tax 0.
- **Room shift golden (contract)**: checks in 201 on 1 Dec, moved to 205 on 2 Dec, 3 nights at ₹3,000.00: **one stay, three charged nights, ₹9,000.00 + ₹450.00 tax**; the study shows no event for 201; the stay screen shows "201 → 205 on 2 Dec".
- **A stay with neither field**: every figure identical to today (all existing goldens and hashes unchanged: `accounting-golden.json`, `tests/rpt-golden/goldens/*`, FY26, server goldens; the only text change is the flash KPI label).

### 9.2 Tests that must exist, on each side
Prototype in `tests/stream-sf3-compstay.mjs` (plus `tests/sync-sf3-compstay.mjs` for the mapping); server in `tests/Hcc.Stays.Tests`, `tests/Hcc.Billing.Tests`, `tests/Hcc.Reporting.Tests`, `tests/Hcc.Integration.Tests/Sf3CompStayTests.cs` (contract §3). **Each line below fails if its rule is removed** (mutation check per money rule, written in the DONE file):

1. Reason < 10 or > 200 characters refused `COMP_REASON` (words pinned). *Mutation: drop the length check.*
2. Reception requests → pending approval, nights keep posting at the normal rate; Manager decides → applied; **Reception cannot approve** (`COMP_APPROVER`); a role with the approval cell narrowed to Request does not approve (the B1 cell test).
3. Manager / Owner request → approved in the same step, record `approver = requester`; server: `decided_by` empty, `approved_by` set, no `CK_approval_sod_decide` violation.
4. A requester cannot decide their own pending request.
5. Rejected and expired approvals change nothing (no record, no reversal, nights unchanged).
6. At booking / check-in / mid-stay: each moment of 3.5 posts what the table says; closed-day nights untouched (`COMP_NO_NIGHTS` when none open); invoiced stay refused `COMP_INVOICED`; departed refused `COMP_STATUS`.
7. A complimentary night posts Rs 0.00, `taxBps` 0, tax 0, **memo = agreed rate**, one line on folio A; no GST snapshot above 0; **no voucher** (accounting projection test). *Mutation: let the night post at the slab bps → the snapshot test fails.*
8. The agreed rate is unchanged by the mark (and by a revoke); `COMP_USE_COMPLIMENTARY` on a rate of exactly 0 from `STAY_RATE_CHANGE` / `ChangeStayRate` / `MOVE` / `ExtendStay`; a positive rate change on a complimentary stay changes only the memo.
9. Re-post: reversal + Rs 0 line in one atomic command; a capped pair is reversed as a pair (both halves) and the new night is one line; idempotent repeat posts nothing; server transaction rolls back wholly on a failure.
10. Revoke: later nights at the agreed rate with the slab, cut by the cap again; earlier Rs 0 nights stay; the memo of a reversed Rs 0 line is no longer counted.
11. Meal plan and extras charged on a complimentary stay; bundled plan posts as a stand-alone food line at the restaurant slab; deposit/advance refund rule unchanged.
12. Two companies / cap / group: a complimentary night never lands on a company folio; company folio exposure counts the nights as 0; no Rs 0 invoice to a company folio; folio A gets the Rs 0 tax invoice (SFQ-8) and its number is consumed.
13. Room shift: `MOVE` records the segment and the change; **no** Rs 0 line, **no** second stay, **no** zero-rate event for the abandoned room; every room-attributing reader uses the segment of the night's date; a complimentary stay that shifts stays complimentary.
14. Readers (each prototype / server pair): occupancy counts the comp night; ADR excludes it (control stay K gives ₹2,000.00, not ₹1,000.00); RevPAR lowered; nights sold / charged nights exclude it; complimentary nights = 3; room-wise revenue column; company business; `SqlCustomerStore` average per night; zero-rate study = 1 event, category Complimentary, not also Zero rate; inventory-exceptions row with approver, reason, memo; flash "Comps"; night audit; digest memo line; agent scorecard; GST report has no taxable row from a Rs 0 line; revenue and trial balance equal to the control.
15. `GetStay`/folio contracts return `complimentary` (record) and each line's `memo`, so server mode shows what the prototype shows.
16. **A stay with neither field is byte-identical to today**: all goldens unchanged; one test posts a normal 3-night stay and asserts every figure equals the pre-lane value.
17. Bill correction of a room rate on a comp night refused `COMP_BILL_CORRECTION`; a credit note against Rs 0 lines credits nothing.
18. After B2 merges: paid upgrade and late check-out on a complimentary night at the **memo-rate slab** (₹8,000 room → 18 %, not 5 %), waiver unchanged.
19. Refusal words identical on both sides: one table-driven test per side that pins all `COMP_*` texts and the `details.reason` codes.
20. Migrations: 4982–4985 idempotent (run twice), append-only triggers throw on UPDATE/DELETE, `MastersMigrationUpgradeTests` and `PermissionSeedCoverageTests` green, `RoleReadMatrixTests` fixture unchanged (no new permission), `GstSpecifiedPremisesPerfTests` not slower (the night query gained one indexed lookup).

---

## 10. Sync mapping (`03 Prototype/src/clients/sync/`)

New file `clients/sync/comp-stay.ts` (registered in `clients/sync/registry.ts` / the money command list beside `money-split.ts` and `money.ts`), block `SF3-C1`:

```
{type:'STAY_COMPLIMENTARY', reload:[...FOLIO,'bookings'],
  precheck: reason 10..200 chars → COMP_REASON text; booking exists,
  send: api.command('MarkStayComplimentary', {stayId: serverId(b.id,'Stay'), reason, scope})}
{type:'STAY_COMPLIMENTARY_REVOKE', reload:[...FOLIO,'bookings'],
  send: api.command('RevokeStayComplimentary', {stayId, reason, scope})}
```
- `APPROVAL` is already mapped (`money.ts`, → `DecideApproval`); the server's `ILfApprovalHandler` for `stay-complimentary` is what executes a pending request, nothing else to map.
- The `reload` list must include the folio slices (`FOLIO` / `FOLIO_SLICES` as `money.ts:415` and `money-split.ts:256` use) **and** `'bookings'`, because a mark changes lines, the record and the stay badge.
- The read side: the booking mapper (`clients/sync/reservations.ts` / `reads.ts`) must map `complimentary`, `complimentaryLog` and each line's `memo` from the server DTOs, otherwise the screen of a server-mode session shows no badge.
- Test `tests/sync-sf3-compstay.mjs`: precheck refusals, the server command name and payload, the reload set (as `sync-sf3-lcoupg.mjs` does for B2).

---

## 11. Screens (desktop and phone)

- **Where the action sits.** On the stay's folio page, in the same action group as the existing "Rate and guests" (`STAY_RATE_CHANGE`, modal in `features/lfmoney/modals.tsx`) and "Split bill" actions: **"Make complimentary"** (and **"Stop complimentary"** when a record is in force, **"Waiting for approval"** when pending). One dialog, registered as a modal id in the folio feature's `register.tsx` with its phone twin in `FeatureRegistration.mobile.modals` (the pattern `SplitRegister.tsx:21` uses for `'sf-move'`). The dialog fields: reason (required, counter 10–200), "from" scope (Tonight and later — default / Every open night / Next night only), and a read-only memo value ("Nights covered: N · value not charged: ₹X"). A warning line if an advance or deposit is held. The Manager / Owner sees "Approve and apply"; anyone else sees "Request approval".
- **Badges.** A "Complimentary" pill on the stay header, the arrivals / in-house rows and the folio (colours as tokens, always with the word); the Rs 0 night lines read "Room night · 11 Dec · Complimentary · memo ₹3,000.00"; the room-change history line "Room 201 → 205 on 2 Dec · by <user> · <reason>" on the stay card.
- **Approvals list** (the folio approvals modal, `features/folio/modals.tsx` ~line 50): `okMsg['stay-complimentary']` = "Complimentary stay approved — the open nights are now ₹0"; kind label from `folioKindLabel`.
- **Phone.** Cards, not tables; one bottom-sheet dialog; every control **48 px** high, text **16 px**, no sideways scroll at 360 px; the memo value and the warning wrap, never shrink (DEC-213: a task never scrolls — the dialog is a short form with the buttons always in view; lists scroll in their panel). Files in `features/folio/` and `v22-fixes.css` (block `SF3-C1`) are watched by `[FIT]`: add one `FROM_MAIN` line in `tests/stream-fit.mjs` naming `compstay` and prove it with `$env:HCC_TEST_ONLY='\[FIT\]'; npm test` through the lock. No hex colours; if a colour is added, `node tools/themes.mjs --write`.
- **Reports screens** gain only columns (complimentary nights, memo value, approver, reason) inside the existing report tables.

---

## 12. Decisions, questions, CA

### 12.1 Proposed register wording (DEC-320…323; the orchestrator enters them; I do not edit the register)

| DEC | Rule | Detail | Status | Source | Owner | Areas |
|---|---|---|---|---|---|---|
| DEC-320 | A complimentary stay is an explicit, approved record on the stay (approver, reason, from-date, memo value), never a rate of ₹0 | Requested by anyone with billing permission; approved by a Manager or the Owner (the approval right PERM-APR-001, same pattern as `SF_LINE_MOVE`; a Manager or Owner who requests approves in the same step); no limit in nights or value (owner, 19 Dec 2026, D-3 defaults); reason 10–200 characters; the agreed rate is never changed; a rate of exactly ₹0 is refused with a pointer to the complimentary action | Proposed (design 19 Dec 2026); owner confirms | SF3 lane compstay (C1), DEC-266, MEAS answer 5 | O | Front desk, Billing, Approvals |
| DEC-321 | A complimentary night posts ₹0.00 with no GST and a memo value | `taxBps` 0, no tax voucher, no ledger entry; the memo value (agreed rate) is stored on the line (server `bill.charge_memo`) and shown in the complimentary report and the Owner digest, never in revenue; the room only is free: meal plan and extras are charged normally; the nights go on the guest folio, never on a company folio; a Rs 0 folio still gets a tax invoice (SFQ-8). GST treatment of a free supply: CA | Proposed; CA to confirm | SF3 lane compstay | O | Billing, GST, Reports |
| DEC-322 | A room shift is a room change on the same stay, not a free night | The move records a segment and a change row (who, when, from, to); the stay, its rate and its nights stay; the abandoned room shows no free night and the zero-rate study no event; room-attributing reports use the segment of the night's date | Proposed; owner confirms (DEC-266 second half) | SF3 lane compstay | O | Front desk, Reports |
| DEC-323 | How reports count a complimentary night | Occupancy yes; nights sold, charged nights, ADR and revenue no; RevPAR counts the room as available; a separate "complimentary nights" measure and a memo value; the zero-rate study lists one event per stay under "Complimentary"; the flash KPI "Comps" reads the record | Proposed | SF3 lane compstay | O | Reports, Measurement |

### 12.2 Open questions for the owner (genuine ones; each with my default; the lane builds the default and lists it under "Defaults used")
1. **Q1 — A rate of exactly ₹0 on a stay (rate change, room move, extension).** Today it is allowed and is how a free stay is given. Proposed default: **refuse it** with `COMP_USE_COMPLIMENTARY` so the only free stay is the approved one. Cost: any existing test or practice that sets rate 0 changes (the build greps the tests; any pin is changed minimally and listed). Risk if allowed: the legacy problem returns (a free stay with no approver).
2. **Q2 — Meals on a complimentary stay.** Default: room only free; meal plan and extras charged. Alternative: an option "room and meal plan free" on the request.
3. **Q3 — Paid late check-out / upgrade on a complimentary stay.** Default: charged (B2 rules, memo-rate slab), the existing waiver available.
4. **Q4 — Which nights does a mid-stay mark cover?** Default: tonight and later (nights on closed days keep their charge); the approver may pick "every open night".
5. **Q5 — A company that pays the room by route**: default is that the free nights go to the guest folio and the company folio shows nothing; the owner may want the company folio to show the nights as "complimentary" lines instead.

(Not a question: who approves and the limit — D-3, decided 19 Dec.)

### 12.3 For the CA (built as the owner decided: no GST on the Rs 0 lines)
1. Is a stay given free to a guest who is not a related person a taxable supply at all (no consideration), and does Schedule I (supply without consideration between related persons / to employees) apply when the guest is a related person or employee? The memo value is stored so that the value of such a supply can be shown.
2. Input tax credit: whether credit on inputs that go into rooms given free must be reversed or apportioned (common inputs, the 5 % room slab normally carrying no ITC), and who computes it. Not built; no GST accounting change.
3. A bundled meal plan on a complimentary stay (default here: a stand-alone food line at the restaurant slab, because there is no priced room to be the principal supply).
4. A nil-value tax invoice (SFQ-8 issues one for a folio with only Rs 0 lines): whether it is reported in GSTR-1 as a nil invoice or skipped, and the effect on the invoice series.
5. The slab of a paid upgrade / late check-out on a complimentary night (by the memo / agreed tariff, B2 default).

---

## 13. Files, blocks and migrations for the build (after approval)

Prototype: `domain/types.ts` (block `SF3-C1`), `domain/streams/comp-stay.ts` (new: record logic, `compNightOf`, `isCompNight`, `stayRoomChanges`, words), `services/mock/handlers/comp-stay.ts` (new: `STAY_COMPLIMENTARY`, `STAY_COMPLIMENTARY_REVOKE`, `ccDecide` for the approval branch), `services/mock/commands.ts` (`addNight` block; the stale `case 'MOVE'` is not edited), `services/mock/handlers/guests.ts` (the live `MOVE`: refuse rate 0, optional `roomChanges` append), `services/mock/handlers/folio.ts` (APPROVAL branch), `services/mock/handlers/stay-rate.ts` + `domain/streams/stay-rate` (refuse rate 0; share the re-post), `domain/streams/folio.ts` (approval kinds), `domain/analytics/types.ts` + `legacy-input.ts` + `legacy-zero.ts`, `domain/reports/study-a/zero-rate-complimentary.ts`, `meas-daily/flash.ts`, `night-audit.ts`, `inventory-exceptions.ts`, `p2-a/common.ts`, `meas-people/agent-scorecard.ts`, `features/folio/*` (dialog, pills, approvals text), `clients/sync/comp-stay.ts` (new) + the mapper, `tests/stream-sf3-compstay.mjs`, `tests/sync-sf3-compstay.mjs`, the `FROM_MAIN` line, `styles/v22-fixes.css` block.
Server: `Hcc.Domain/Billing/BillingRules.cs` (`AdjustmentAction.StayComplimentary`, code `"stay-complimentary"` in the two string maps and the folio-bound list at line ~134), `Hcc.Domain/Stays/StayComplimentaryRules.cs` (new: reasons, words, plan), `Hcc.Application/Stays/StayComplimentaryService.cs` (new: store port, `MarkAsync`, `RevokeAsync`, `DecideAsync`, re-post), `Hcc.Application/Billing/BillingService.cs` (`PostRoomNightAsync` block), `Hcc.Application/Invoices` (nothing; SFQ-8 kept), `BillCorrectionService` (refusal), readers `MeasDailyReportsA/B`, `SqlAnalyticsInputSource` (+ `LiveChargeSql`), `SqlStudyPackFacts`, `RoomWiseRevenueReport`, `CompanyBusinessReport`, `SqlCustomerStore` average, `SqlGstMasterStore.MaxUnitTariffSql` (read-only check: a Rs 0 night must not zero the pair tariff), exposure (`SqlCompanyCreditStore.FactsSql`, `GroupEstimate.Exposure`), digest (`DigestDrafts.cs`), `Hcc.Api` endpoints + composition (`HccComposition.cs`), DTOs, migrations 4982–4985, `Hcc.slnx` lines, `migrations.lock.json`.

---

## 14. Overlap with lane B2 `lcoupg` — what must wait for B2's merge

B2 is built now in `worktrees\sf3-lcoupg`. Its diff against `claude/sf3` at the time of this note (read-only `git diff --stat`) touches, in the prototype: `domain/streams/config.ts`, `domain/streams/turnaway.ts`, `features/folio/UpsellModal.tsx`, **`services/mock/handlers/folio.ts`**, `services/mock/handlers/meas-desk.ts`, `tests/stream-meas-desk.mjs`, and its own tests. The server half of B2 is not on the branch yet (per its brief: `Hcc.Operations/Meas/MeasCaptureService.cs`, `BillingService` charge posting, GST master lookup, `Hcc.Application/Configuration`).

| File | Why C1 must wait |
|---|---|
| `03 Prototype/src/services/mock/handlers/folio.ts` | B2 edits it now; C1 appends the `stay-complimentary` branch to the same APPROVAL chain (B1 also has a branch there) |
| `08 Production/src/Hcc.Application/Billing/BillingService.cs` | B2 edits the charge-posting path (`PostLateCheckoutAsync` and the UPG/LCO posting) in the same file where C1's `PostRoomNightAsync` block goes; the line-ending check (`git diff --stat` vs `--ignore-cr-at-eol`) bit this file in SF2B |
| `08 Production/src/Hcc.Application/Billing/BillingPorts.cs` | store ports for charge posting; C1's `IStayComplimentaryStore` is a new interface in the stays area, but the `BillingService` constructor / DI registration is shared |
| `Hcc.Operations/Meas/MeasCaptureService.cs`, B2's slab helper (`gstForRoomNight` caller / server `gst.RoomNightAsync` use) | C1's hook: the slab of a paid upgrade / late check-out on a complimentary night must read the memo / agreed rate, not the Rs 0 line; verify after B2's merge and add the test (9.2 #18) |
| `domain/streams/config.ts`, `features/folio/UpsellModal.tsx`, `meas-desk.ts` | not edited by C1, but the C1 dialog sits in the same folio feature; rebase after the merge to avoid a `FROM_MAIN` conflict in `tests/stream-fit.mjs` |
| `domain/types.ts` | both append optional fields in their own marked blocks (`SF3-B2` / `SF3-C1`); no logical conflict, textual merge only |

Files C1 owns that B2 does not touch and that could be started early if the orchestrator allows (all documents-only until released, so none is started): everything under `domain/streams/comp-stay.ts`, `handlers/comp-stay.ts`, `clients/sync/comp-stay.ts`, migrations, `StayComplimentaryService.cs`, the readers. The contract says C1 starts from the merged head of B2: I keep that.

---

## 15. What I could not determine from the code (to settle when the build starts)

1. Whether `bill.charge`'s CHECK allows `amount_paise = 0` for kind `room` outside the rate-change path (the rate-change re-post proves a Rs 0 room line can be inserted today; confirm the exact constraint and `UQ` on `(folio, service_date)` for room lines when a reversal and a new line share a night).
2. The exact server permission `MoveFolioCharge` asks (I name "the same cell as `SF_LINE_MOVE`"); `BillingPermissions.ChargePost` is the likely constant.
3. Which room-attributing readers use `b.room` (current room) for a past night instead of the segment — I read `gstr1.ts` (uses segments) but did not read room-wise revenue, occupancy-by-room or the server twins line by line. This decides whether a moved stay's earlier nights show under the wrong room.
4. Whether the room-night accounting projection posts a nil journal for a Rs 0 line (and how the prototype accounting treats an amount-0 line). The rule I want is "no voucher"; the test pins it, the code may need an `amount == 0` guard.
5. Where the prototype Owner digest builder hosts a non-red informational line (`meas-digest-wiring.ts` feeds only red rows); the server host is `DigestDrafts.cs` / `DigestDraftProjector`.
6. Whether the legacy VB6 zero-rate workbook rows are needed to reconcile the "Complimentary" category label (not opened: confidential, outside this lane's turn).
7. Whether any existing test pins a stay rate of 0 (`stream-sf-golden.mjs`, `stream-meas-study-a.mjs`, hall tests matched a loose grep; they are probably about other rates). Needed for Q1.
8. Whether the booking mapper in `clients/sync/` already carries unknown optional Booking fields through, or needs explicit mapping of `complimentary` / `memo` (section 10).

## 16. Contract and brief text to correct in the build commit (owner answer: D-3 of 19 Dec and MEAS answer 5)
- Contract §3 C1 row says migrations **4980–4985**; §5 reserves **4982–4987** (the note and the task use 4982–4987).
- Contract §3 / the brief name `services/mock/commands.ts` `case 'MOVE'` as the place that records a room change. The live handler is `services/mock/handlers/guests.ts`; the room change is already recorded. The brief's new command `STAY_ROOM_SHIFT` is **not** built (nothing to record that `MOVE` does not already record); remove it from the file list and the C1 test list.
- The brief proposes `Booking.stayKind`; this note uses `Booking.complimentary` (the readers already read that name).
- The brief's default "a stay marked after nights were posted: refused once any night is invoiced; before that the posted nights are reversed and re-posted at 0" is kept, with the extra rule that nights on closed days are never re-posted.
