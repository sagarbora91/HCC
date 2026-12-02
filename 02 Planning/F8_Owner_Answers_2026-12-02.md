# F8 owner answers (2 December 2026)

Answers given by the owner (Sagar) on 2 Dec 2026 to all 33 questions of `F8_Owner_Questions_2026-11-08.md`. "As built" = the default stays. "CHANGE" = the built default must be changed; **none of the changes is built yet**. DEC numbers are assigned when the register is updated (next free DEC-293).

## A. Changes (14)

| Id | Owner's answer | What it means for the code |
|---|---|---|
| SFQ-2 | **A company may pay only up to a fixed amount per night; the guest pays the rest of the room rate.** | One night is cut into two lines on two folios (company up to its cap, guest the remainder). Sizeable; reverses SF-CONTRACT §3 / §8 R5. **CA:** two invoices for one night, value and GST split. |
| SFQ-3 | **The guest pays meals.** A rate that includes breakfast as one price (CP rate) stays whole on the company's folio; only meals charged separately (extra breakfast, lunch, dinner, a meal plan posted as its own line) go to the guest's folio. | Routing category `room` no longer carries a separately priced meal plan. **CA to confirm** GST for separate plans. |
| SFQ-5 | A posted charge may be **moved to another folio** of the stay before check-out, with Manager or Owner approval; logged. | New command (removes Deviation 6). |
| SFQ-8 | A folio that ends at Rs 0 **still gets a tax invoice**. | Removes "no invoice for a Rs 0 folio" (§5.2). **CA:** a nil-value tax invoice uses a number in the GST series; confirm it is acceptable in GSTR-1. |
| SFQ-10 | A **group member may have a split bill** (organiser pays the room, guest pays extras, a company pays part). | Split folio inside the group module (removes Deviation 5). Needs a design first. |
| SFQ-11 | On a split stay a wrong bill may also be **cancelled and re-issued with a new number** (LF A2), not only credited. | Removes the refusal in §3. |
| SFQ-12 | The refundable deposit sits on **the folio of whoever paid it** and is returned to that payer. | Removes "deposits live on A" (§3). |
| SFQ-14 | **Two different companies** may each pay a part of one stay. | Removes "at most one company folio per stay" (§2.2); D7 exposure and guards per company folio. |
| SFQ-15 | Invoice numbers on a split stay: **company folio(s) first, then the guest**. | Was letter order A first (§5). With two companies: order between them to be fixed in the design (proposal: letter order among company folios, then Udhaar, then guest). |
| SFQ-20 | Discount or credit note on a folio with no room night and mixed GST rates: **line by line**, at the named line's rate. | Replaces the refusal (§6). **CA to confirm.** |
| QWQ-1 | Key cards not cancelled for departed rooms, backup not OK and POS checks still open **all block Close day**. **Owner or Manager may override with a written reason**; logged, shown on the Owner's digest. | Three new blockers + an override command (§13). |
| QWQ-5 | Advances held turn red when a refund is owed or the advance is older than **30 days** (was 90). | Threshold change. |
| RPQ-3 | Add a **"correct payment type"** action with Manager or Owner approval and a reason; build the report `rpt.money.payment-corrections`. | New command + report. Money rule: Opus lane. |
| RPQ-4 | HCC **calculates depreciation and written-down value** per asset. | Register columns + a rate per asset class. Changes the "depreciation stays with the CA in Tally" part of DEC-138 / DEC-140. **Blocked on the CA's rates and method.** |
| RPQ-6 | The **Manager also sees the licence-expiry report**; Reception and Cashier keep the company-credit report. | Licence expiry: Owner + Accountant + Manager. Company credit: as built. |

(15 rows: RPQ-6 is half a change.)

## B. As built (19)

| Id | Answer |
|---|---|
| SFQ-1 | Up to 4 folios per stay. |
| SFQ-4 | Reception, Manager and Owner may set up a split; no approval. |
| SFQ-6 | Night over the company limit: posted, shown red, company credit refused at check-out until the limit is raised or the guest pays. |
| SFQ-7 | An extra that would cross the company limit is refused; the desk posts it to the guest. |
| SFQ-9 | Guest's folio: guest's name, no GSTIN (his own GSTIN if he is a registered business). |
| SFQ-13 | Manager's Rs 10,000 approval limit counts **per company folio** (also with two companies). |
| SFQ-16 | A local customer may pay a folio on Udhaar within his limit. |
| SFQ-17 | A folio can be removed only while nothing is posted or paid on it (with SFQ-5 it can be emptied first). |
| SFQ-18 | A credit note on a company folio given on credit **reduces what the company owes automatically**. The integrator's note on today's behaviour must be checked against this; CA to confirm. |
| SFQ-19 | Hotel GSTIN not set: check-out goes ahead, invoices issued afterwards. |
| RPQ-1 | No fourth report batch now; the waiting reports go to F9 / F10 planning. |
| RPQ-2 | ADR trend report stays in the catalogue, not built. |
| RPQ-5 | Rate sheet: Owner + Manager. |
| QWQ-2 | No overbooking (+0 for every type). |
| QWQ-3 | Kitchen display amber after 10 minutes, red after 20. |
| QWQ-4 | Booking against a minimum-stay / closed-to-arrival rule is refused; an approver may override. |
| QWQ-6 | CCTV / DG checklist as listed. |
| QWQ-7 | No automatic no-show; the desk marks them, the charge is shown not posted. |

## C. For the CA (new, from these answers)

1. Per-night company cap (SFQ-2): how the value and GST of one room night are split over two invoices; which rate slab applies when the full tariff and the two parts fall on different sides of Rs 7,500.
2. Separately charged meal plan on the guest's folio while the company pays the room (SFQ-3).
3. Rs 0 tax invoice (SFQ-8).
4. Line-by-line discount / credit note on a mixed-rate folio (SFQ-20).
5. Depreciation rates and method per asset class (RPQ-4).
6. Credit note reducing a company receivable automatically (SFQ-18).

## D. Next

These changes are a wave of their own (working name **SF2**): money and GST rules, so Opus lanes and a full gate. Suggested order: small ones first (QWQ-5, RPQ-6, SFQ-15, QWQ-1, SFQ-12, SFQ-11, SFQ-8), then the commands (SFQ-5, RPQ-3), then the structural ones (SFQ-14, SFQ-3, SFQ-20, SFQ-10, SFQ-2), RPQ-4 when the CA has answered. Not started; needs the owner's go and free PC memory.
