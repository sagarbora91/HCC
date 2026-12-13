# SF2B lane `grpsplit` — design note (SFQ-10: a split folio inside a group booking)

Written before any code, 12 Dec 2026, on `claude/sf2b-grpsplit` (cut from `claude/sf2b` 8ff5a54c). Owner defaults confirmed in DEC-303 / DEC-304: the organiser is never a folio payer; the same company as the group's company may not also pay a folio of a member; a master-routed line is re-routed to the guest before it can be moved.

## 1. Facts found in the code (each checked)

| # | Fact | Where |
|---|---|---|
| F1 | The group master is **not** a `bill.folio`. It is a ledger: `grp.master_entry` (transfer / payment / deposit / refund / attrition) plus `grp.line_route` (one append-only row per member charge: net_target, tax_target, seq). Revenue and GST post once, on the member's own `bill.charge` rows. | `SqlGroupStore.LoadAsync`, `GroupLedger.Build` |
| F2 | A "transfer" is a `company-credit` receipt on the member's folio (`BillingGroupFolioPort.TransferToMasterAsync`) plus a `transfer` master entry; it is not a reversal. The folio used is `MemberRow.FolioId`, loaded as `bill.folio … folio_seq = 1` (already folio A after F8). | `GroupCommands.TransferAsync`, `SqlGroupStore` member query (line 368) |
| F3 | The group's **charge and receipt loads join every folio of the member's reservation** (`bill.charge c JOIN bill.folio f … JOIN @m`, no `folio_seq` filter). Today that is harmless because a member can have one folio; after this lane it would pull the lines of folios B–D into the master share. This is the one real double-count risk. | `SqlGroupStore.LoadAsync` queries 7 and 8 |
| F4 | Every group consumer reads the same `GroupSnapshot` through `GroupLedger.Build`: routing (`ApplyRoutingAsync`, `RouteAsync`), reroute, transfer, settle, `MasterExposure` (company credit), `GroupQueries` (member views, `MasterSharesForFolioAsync`, group invoice data). Filtering once in the ledger therefore fixes all of them. | `GroupCommands`, `CompanyCredit.MasterExposure`, `GroupQueries` |
| F5 | No group invoice exists: `InvoiceService` refuses source kind `group`. A member's folio-A invoice lists every line on A, master-routed or not. Unchanged and stated under "Not built". | `InvoiceService` |
| F6 | Company exposure on the server (`SqlCompanyCreditStore.FactsSql`): the set `@s` = stays with THIS company's own live company folio (counted for that folio only) **or** stays whose `r.company_id = @c` with no live company folio and **not** a member of an open group billed to `@c`. The master side comes from `groups.LoadAsync` → `MasterExposure` (routed shares + attrition − master receipts). With F3 fixed these two never overlap, provided a member never has a company folio for the group's own company (rule 3 below). No SQL change is needed in `FactsSql`; a test proves it. | `SqlCompanyCreditStore.cs:45-66`, `CompanyCredit.cs:117-167` |
| F7 | The group-member flag today: `SqlSplitFolioStore.LockStayAsync` returns `GroupMember` (`group_block_id IS NOT NULL` or a `grp.member` row); `SplitFolioRules.EnsureCanOpen` refuses with `SF_GROUP_MEMBER`. `AttachGroupMember` checks nothing about folios. | `SplitFolioRules.cs:65`, `GroupCommands.MemberAsync` |
| F8 | Prototype: no routing, transfer or master ledger. A `billTo: 'company'` block bills the member's **whole stay** to the block company: `grpAccountOf`, `grpCompanyBookings`, `grpBookingExposure`, company credit at check-out on the non-split path. `SF_FOLIO_OPEN` refuses a member (`isGroupMember`); the phone editor shows `MF_GROUP_MESSAGE`. | `groups.ts`, `handlers/folio-split.ts:48-55`, `mobile/frontdesk/routing.ts` |
| F9 | Prototype double-count / loss risks once a member may be split: (a) `sfStayExposureFor` for the block company X on a split member with a company folio for Y returns 0 (X loses the member); (b) with only a guest folio B it counts the **whole** stay for X (B included); (c) `grpReceivable` / `company-credit` report take a company-credit receipt on folio A only when `sfReceiptCompany` names X, which for a block member is `undefined`; (d) `sfCompanyLines` (company-business) gives X nothing on such a stay; (e) check-out settles company credit only on folios whose payer kind is company, so folio A of a block member could never go to the block company. | `groups.ts:174,202`, `folio-split.ts:97-130`, `handlers/folio.ts:278-312, 470-486` |

## 2. The design (what is built)

**R1 A group member may be split.** `SF_GROUP_MEMBER` is removed on both sides (code, reasons list, phone note, SF-CONTRACT deviation 5 and §4). Payer kind `group` stays refused (`SF_PAYER_KIND`); the organiser is reached through the group module.

**R2 Only folio A talks to the group.** Group routing, the master share, `ApplyGroupRouting`, `RerouteGroupCharge`, `TransferGroupMember`, `SettleGroup` and every group query see only the lines and receipts of the member's folio A (`folio_seq = 1`). Built by flagging `MemberCharge` / `MemberReceipt` with `Primary` (default `true`, set from `folio_seq = 1` by the SQL load) and filtering on it in `GroupLedger.Build` (F4). A line on B–D never gets a `grp.line_route` row; `RerouteGroupCharge` on such a line is refused `GRP_LINE_NOT_ON_PRIMARY`. Each line has exactly one payer: master (A, routed to master), guest (A, routed to guest), or the payer of B–D. The transfer receipt stays a `company-credit` receipt on folio A (exception added to the SF-CONTRACT receipt table, because `EnsureReceiptFolio` otherwise demands a company folio on a split stay: the transfer goes through `IGroupFolioPort`, not through `EnsureReceiptFolio`, so no rule change is needed there; the contract text says so).

**R3 No second folio for the group's own company.** `SF_GROUP_SAME_COMPANY` on `OpenFolio` (member of an open group whose `group_account.company_id` = the folio's company; prototype: member of a `billTo: 'company'` block whose company is the folio's company) and on `AttachGroupMember` (an already split stay with a live company folio for the group's company). A different company is allowed. Server: `SplitFolioStay.GroupCompanyId` read in `LockStayAsync`; the attach check reads the stay's live company folios through a new `IGroupStore.LiveCompanyFolioCompaniesAsync`.

**R4 Moves.** `SF_LINE_MOVE` of a line **away from folio A** is refused `SF_MOVE_GROUP_ROUTED` while the line has a persisted `grp.line_route` row whose target is master for net or tax (server: `ISplitFolioStore.ChargeIsMasterRoutedAsync`, one SQL read inside `PlanAsync`; it runs at the request and again at the approval). A line moved **to** A is a new line with no route and follows the group rules. B↔C↔D moves are unaffected. The prototype has no routed lines, so it has no such refusal (stated, not faked).

**R5 Exposure counted once.** Server: F6 + R2 + R3 give company X (the group's company) = master share of A's routed lines + attrition − master receipts (and nothing from any stay of that group via `@s`), company Y with a folio on a member = that folio only. Test by hand-worked figures. Prototype: for a split member of a `billTo: 'company'` block, X counts **folio A** (`sfFolioExposure(A)`), a company folio Y counts its own; a split member with only guest folios counts folio A for X (not the whole stay).

**R6 Check-out and invoices.** A split member checks out like any split stay (one invoice per folio with a posted line, DEC-294 order; folio A's invoice still lists its master-routed lines; no group invoice — **Not built**). Prototype: for a member of a `billTo: 'company'` block, company credit at check-out and `COMPANY_CREDIT_REQUEST` apply to **folio A's balance only** (the block company), other folios settle by their own payer; the credit check uses the block company's limit with folio A's exposure (`sfCompanyCreditCheck`).

**R7 Group tax category.** `tax: master | guest | follow` keeps working on A's lines as today. Split-folio I3 (GST stays with its line) is about folios and is not touched.

**R8 Reports.** See section 4.

## 3. Prototype receipts and credit (F9 c)
`grpReceivable` and the company-credit report accept a `company-credit` receipt on folio A of a block member for the block company: a helper `sfBlockCompanyOf(s, b)` (block billed to a company that holds the booking) is used wherever "the company a receipt on A is owed by" is decided. `sfReceiptCompany` keeps its signature (no `State`); the callers add the block rule.

## 4. Report list (R8)
| Report / query | Reads | Split member counted once? |
|---|---|---|
| Server `CompanyBusinessReport` (rpt.guests.company-business) | `bill.charge` by folio: company folio → its company; any other folio → `inv.reservation.company_id` | Yes: each line has one folio, so one company. **Pre-existing gap, left alone:** a block member whose `company_id` is not the group company is not credited to the group company here (the master is not an `inv.reservation.company_id`). |
| Server `SqlMoneyReportSource` (company folio part, `payer_company_id`) | per-folio company | Yes (one folio, one company). |
| Server accounting reconciliation (`Reconciliation`, `SqlAccountingStore` reading `grp.master_entry`) | master entries only (transfer, payment, deposit, refund, attrition) | Yes: a transfer is one entry; only A's lines can be routed (R2), so no entry arises from B–D. |
| Server `GroupQueries` member views, `MasterSharesForFolioAsync`, group invoice data | `GroupLedger` | Yes after R2: B–D lines are not in the ledger; `MasterSharesForFolioAsync(folio B)` returns nothing. |
| Server `SqlCompanyCreditStore.FactsSql` + `MasterExposure` | see F6 | Yes (test). Pre-existing: the `transfer` company-credit receipt has `company_id` NULL, so it is not in `Credits`; left alone and listed. |
| Prototype `company-business` (`sfCompanyLines`) | folio lines per company | Fixed: block company gets folio A's lines of a split member; a company folio Y its own. |
| Prototype `company-credit` (P2-B statement) | `grpCompanyBookings`, receipts | Fixed (R3 helper). |
| Prototype `high-balance`, `collection-detail`, `credit-bills` | per-folio balances / `sfView` | Unchanged: they read folios, each line once. Verified by the new golden test (stay total = Σ folios). |

## 5. Decisions where the code forced a choice
1. The `SplitFolioStay` record gets an optional `GroupCompanyId`; `EnsureCanOpen` keeps its `groupMember` bool (now meaning "is a group member") and gains an optional `groupCompanyId`: no existing call site changes.
2. `GRP_LINE_NOT_ON_PRIMARY`, `SF_GROUP_SAME_COMPANY`, `SF_MOVE_GROUP_ROUTED` are `details.reason` values on existing error codes (`INVALID_TRANSITION`), as every other `SF_*` reason.
3. Migrations: none needed (4969–4973 stay unused).
4. An `UpdateGroup` that later changes the group's company to one that already holds a folio on a member is **not** checked (open point, listed in the DONE file).

## 6. Not built
Group invoice (folio A's invoice lists the master-routed lines as today); organiser as a folio payer; a prototype master ledger; automatic move of a routed line.
