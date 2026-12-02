# MEAS owner answers (2 December 2026)

Answers given by the owner (Sagar) on 2 Dec 2026 to `MEAS_Owner_Questions_2026-11-08.md` (numbers below are that sheet's). "As built" = the default stays. "CHANGE" = work to do; **none of it is built yet**. DEC numbers are assigned when the register is updated. Question 26 (go-ahead to merge) is overtaken: wave MEAS was merged and gated on 8 Nov 2026 and is on GitHub `main`.

## A. Changes

| No. | Owner's answer | What it means |
|---|---|---|
| 1, 3 | Old-years money: rooms stay as they are; **hall bills are shown as their own separate "halls" line**, and unpaid hall bills as their own bad-debt line. Not mixed into the rooms total. | Study reports get a halls line (billed and bad debt) for the legacy years; rooms figures unchanged. |
| 2 | Bad debt of an old unpaid bill goes under **the year on the bill number** (`legacy_fy`), as in the old workbook. | Was bill date. Changes 2025-26 / 2026-27 bad-debt rows; DEC-265 still holds (all legacy receivables are bad debts). |
| 4 | **The real demand curve drives the suggested room rates now** (`yldOccReal` wired into `yldOcc`). | ROOM PRICES: suggested rates change for every night once built; the manual override still wins. The orchestrator recommended waiting a month; no back-test on real data has been run. Opus lane; back-test first and show the owner the before / after rates. |
| 5 | Complimentary stay type (DEC-266): **build with the next wave**. | Joins wave SF2. |
| 6 | Legacy "rate changed from A to B": **extend the loader** so the zero-rate study matches the workbook. Hall event counts stay a rough count. | Loader change (`tools/legacy/extract.py` + import). |
| 10 | Paid upgrade and late check-out charges follow **the room's GST slab** (5 % up to Rs 7,500 a night, 18 % above). | Wires `MEAS_CHARGE_NOT_WIRED` on the server; the prototype changes from 18 % "other services". **CA to confirm.** |
| 15 | On-the-books revenue is shown **including GST**. | Was before GST. Pace percentages unchanged; label the column "incl. GST" because ADR elsewhere stays before GST. |
| 16 | Late check-out fees: **different amounts** (owner to give the amounts and times). Check-in 12:00, check-out **11:00**. | Amounts pending. The paper manual-system forms say check-out 12:00 noon: they need a revision to 11:00. |
| 19 | Meters read daily: **electricity main and generator hours only** (no water meter, no LPG count). | Default meter list reduced. |
| 20 | FF&E reserve **5 %** of revenue (was 3 %). | Default target value. |

## B. As built

| No. | Answer |
|---|---|
| 7 | Upsell target Rs 50 per arrival (setting `meas.target.upsellPerArrival`). |
| 8 | Linen cost per night: setting left empty until two months of data. |
| 9 | Survey entry inside the staff apps: **any signed-in staff** (as built; the orchestrator recommended desk roles only, because staff could file answers as guests). |
| 11 | Overbooking report keeps the money column, visible to money roles only. |
| 12 | Old "extra" amounts count as other income. |
| 13 | Changeover: in-house guests are **re-entered in HCC**; old nights stop at the changeover date. The exact date (30 or 31 Oct 2026 in the papers; the real go-live date will be later) is fixed at go-live. |
| 14 | Supervisor sees no money. |
| 17 | Logging lost enquiries is optional at first. |
| 18 | Survey at go-live: QR card on the hotel network plus desk entry. The guest QR page is still to be built. |
| 21 | No overbooking; stay rules refused with approver override (same answers as F8 QWQ-2 / QWQ-4). |
| 22 | High balance: Rs 5,000 or any balance older than 2 nights. |
| 23 | Targets: occupancy 35 %, ADR Rs 2,050, NPS 30, repeat 25 %, overtime 10 % to start. |
| 24 | Monthly pack on the 1st to Owner and Manager (Manager's copy without receivable names). |
| 25 | Name-and-mobile lists: Owner and Manager; Accountant sees receivable names only. |

## C. Still needed from the owner

1. Late check-out fee amounts and times (question 16).

## D. For the CA

1. GST on paid upgrades and late check-out following the room slab (question 10).
