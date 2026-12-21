// F7 report registration (F7-CONTRACT §6). Each report lane adds ONE import line inside its own block; the engine (R1) calls these on load.
// F7-R1
import './money/revenue-by-category-tender'; // engine demo report (F7-CONTRACT §4)
// F7-R1 end
// F7-R3
import './guests/movement-register';
import './guests/guest-register';
import './guests/form-c-register';
import './guests/rate-changes';
import './rooms/room-status';
// F7-R3 end
// F7-R4
import './money/shift-report';
import './money/collection-detail';
import './money/credit-bills';
import './money/expense-register';
import './money/expenses-by-head';
// F7-R4 end
// F7-R5
import './tax/sac-summary';
import './tax/documents-issued';
import './tax/gst-by-bill';
import './tax/invoice-register';
import './tax/bill-corrections';
import './tax/gst-summary';
import './tax/paper-reports'; // PAP lane 5
// F7-R5 end
// F7-R6
import './acc/trial-balance';
import './acc/statement';
import './acc/day-book';
import './acc/pl';
import './acc/balance-sheet';
import './acc/cash-ratio';
import './acc/ageing';
import './acc/tally-xml';
// F7-R6 end
// F7-R7
// F7-R7 end
// F7-R8
import './built/pack';
import './built/money';
import './built/rest';
import './built/stock';
import './built/admin';
// F7-R8 end
// F12-RPT-DAILY
import './meas-daily/flash';
import './meas-daily/regrets';
import './meas-daily/rate-variance';
import './meas-daily/room-discrepancy';
import './meas-daily/high-balance';
import './meas-daily/allowances-voids';
import './meas-daily/no-show-cancel';
import './meas-daily/inventory-exceptions';
import './meas-daily/cashier-variance';
// F12-RPT-DAILY end
// F12-RPT-REVENUE
import './meas-revenue/demand-calendar';
import './meas-revenue/pickup-pace';
import './meas-revenue/displacement';
import './meas-revenue/overbooking-wash';
import './meas-revenue/restriction-effect';
import './meas-revenue/rate-parity';
// F12-RPT-REVENUE end
// F12-RPT-GUEST
import './meas-guest/satisfaction';
import './meas-guest/reputation-index';
import './meas-guest/service-recovery';
import './meas-guest/desk-timing';
import './meas-guest/upsell';
import './meas-guest/repeat-loyalty';
// F12-RPT-GUEST end
// F12-RPT-HK
import './meas-hk/hk-productivity';
import './meas-hk/ooo-days';
import './meas-hk/ppm-compliance';
import './meas-hk/utilities-per-room';
import './meas-hk/linen-cost';
import './meas-hk/asset-life';
// F12-RPT-HK end
// F12-RPT-PEOPLE
import './meas-people/staff-productivity';
import './meas-people/attrition';
import './meas-people/agent-scorecard';
import './meas-people/training';
import './meas-people/staff-pulse';
// F12-RPT-PEOPLE end
// F12-STUDY-A
import './study-a/revenue-monthly';
import './study-a/year-comparison';
import './study-a/index-vs-base';
import './study-a/fy-deep-dive';
import './study-a/occupancy-history';
import './study-a/operations-patterns';
import './study-a/rooms-and-rates';
import './study-a/zero-rate-complimentary';
import './study-a/receivables-bad-debt';
// F12-STUDY-A end
// F12-STUDY-B
import './study-b/index';
// F12-STUDY-B end
// F12-STUDY-PACK
import './study-pack/management-pack';
// F12-STUDY-PACK end
// F12-DIGEST
import './meas-digest-wiring';
// F12-DIGEST end
// F8-RPT-P2-A
import './p2-a/reservations-register';
import './p2-a/guest-tariff';
import './p2-a/company-business';
import './p2-a/userwise-activity';
import './p2-a/service-lines';
import './p2-a/room-wise-revenue';
import './p2-a/rooms-left';
import './p2-a/allocation-grid';
// F8-RPT-P2-A end
// F8-RPT-P2-B
import './p2-b/cash-count-sheet';
import './p2-b/counter-bills';
import './p2-b/refunds';
import './p2-b/discount-log';
import './p2-b/bank-book';
import './p2-b/company-credit';
import './p2-b/licence-expiry';
// F8-RPT-P2-B end
// F8-RPT-P2-C
import './p2-c/asset-register';
import './p2-c/leave-balances';
import './p2-c/grn-register';
import './p2-c/sales-by-item';
import './p2-c/voids';
import './p2-c/payment-corrections'; // SF3-B1 rpt.money.payment-corrections
import './p2-c/scheduled-runs';
import './p2-c/cancelled-lines';
import './p2-c/rate-sheet';
// F8-RPT-P2-C end
export {};
