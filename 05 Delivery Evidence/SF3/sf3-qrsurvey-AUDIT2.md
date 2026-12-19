PASS WITH NOTES

# SF3 lane C2 `qrsurvey` — Opus re-check after fix round 1 (security)

Branch `claude/sf3-qrsurvey`. Fix round audited: `2b9863b9..128a3461` (23 files, +833 / −80; migration 4989). First audit: `sf3-qrsurvey-AUDIT.md` (`94f60589`). Auditor: Opus, 19 Dec 2026. No product code or test was changed; the only output is this file.

**Plain verdict.** All five should-fix items of the first audit are fixed, and I could not find a remaining way to tell a valid card from an unknown one by status or body. The switch `meas.survey.qrPublic` is unchanged: Owner-only, default OFF. While it is OFF, the public routes answer `{open:false}` / 404 "The survey is closed." before the body is even read. **One new should-fix:** in **server mode** the card sheet always shows "Today: 0 accepted · 0 dropped", because the loader never sets the `day` the sheet compares against. A flood is therefore invisible exactly where it matters, in the production build. The "last used" and "old card tried" figures do work. It is a one-line fix and does not block the merge into `claude/sf3`, but it should be fixed before the Owner turns the switch on.

## The five findings, one by one

### F1 — token validity oracle: **fixed**
`08 Production/src/Hcc.Operations/Meas/QrSurveyService.cs` lines 80–140 (`SubmitAsync`). Every check that can refuse now comes **before** the token lookup (line 107), and none of them depends on the token: key length (> 80), extra members, scores, consent, comment length, ID number, phone / e-mail. After the lookup every path ends in the same `Thanks`:
* unknown token;
* retired token (counted for staff);
* answer already saved under the same client key (the runner key is a fresh GUID per call, so `IDEMPOTENCY_MISMATCH` can no longer happen);
* card over its daily cap.

The two quiet paths write an audit line (`MEAS_SURVEY_DUPLICATE` / `MEAS_SURVEY_CAP`) with the client id only, no room and no token.
Checked by reading, and by a mutation of my own (results below): moving the comment/score check after the lookup must break the equality test.
**Residual:** the valid path still opens a transaction (lock, duplicate check, day slot, insert, audit). The unknown path runs one lookup plus one `UPDATE` on the retired table. Response time still differs by milliseconds; this is not masked and is listed. Exceptions that only a valid path can raise are theoretical: an SQL deadlock between two answers for the same card on `UPDLOCK, HOLDLOCK` would be a 5xx only on the valid path. Not a practical oracle with 128-bit tokens and the address limit.
**Status route:** unchanged; it returns only `{open}` and is limited per address.

### F2 — "Renew this card": **fixed**
`03 Prototype/src/features/services/QrSurvey.tsx` lines 102–107 (`RenewConfirm`) and line 143: the Renew button now only opens a confirmation. "Yes, renew room N" says that the printed card stops working at once and answers will be dropped. Staff see per card: made, renewed, last used, today's accepted / dropped, and old-card attempts since the renewal. On the server, migration 4989 adds the columns and `meas.survey_token_retired`. A renewal inserts the old token there (`SqlSurveyTokenStore.IssueAsync`), and an attempt with it increments `retired_attempts` (`NoteRetiredAttemptAsync`). The guest still gets the normal thanks. None of these tables joins `meas.survey`. See finding N1 for the server-mode display gap.

### F3 — QR address source: **fixed**
The new Owner setting `meas.survey.guestAddress` (`MeasurementCatalogue.cs` line 158; prototype `measure.ts` line 191) feeds the sheet, which no longer reads `location`. `gsvGuestBase` keeps only the origin. `GuestAddressProblem` / `gsvGuestAddressProblem` refuse:
- an empty address;
- a scheme other than http(s) (capacitor and file origins fail here);
- `localhost`, `127.*`, `::1`, `0.0.0.0` and `*.localhost`.

The words are the same on both sides. "Make the missing cards" and "Print the cards" are disabled with the reason shown, and the server command is refused with `MEAS_ADDRESS`. Note: because the card keeps only the origin, the HCC page must be served at the root of that address (it is, today).

### F4 — rate limits and traceability of floods: **fixed, with the server-mode display gap N1**
A daily cap per card, `meas.survey.qrDailyCap` (Owner, default 20, 1–500), is counted from stored data: server `meas.survey_token_day` under `UPDLOCK, HOLDLOCK` inside the answer's transaction; prototype in the saved state. It therefore survives a restart and a second server. Over the cap the guest gets the same thanks, nothing is stored, and the drop is counted. Staff stop a flood by renewing the card, after which the old card only adds to "Old card tried". The 10-minute limits are unchanged (in memory, reset on restart: accepted).
Not done, and optional in the first audit: a hotel-wide hourly cap, and a room id on survey rows. Many cards together can still add 20 answers a day each, and the address limit is the only cap across cards.
The server counts the day in UTC (05:30–05:30 hotel time); the prototype uses the hotel clock day. That twin difference is documented.

### F5 — request size limit: **fixed**
`08 Production/src/Hcc.Api/Endpoints/QrSurveyEndpoints.cs` lines 30–40 and 64–70: the body is no longer a bound parameter. The order is: address limit, then open/closed, then the body read with a 4,096-byte cap. A `Content-Length` over the cap is refused before reading (422 "The request could not be read."). A chunked body over the cap trips `IHttpMaxRequestBodySizeFeature`, whose `BadHttpRequestException` is mapped to the same 422 and words by `HccErrorMiddleware.cs` line 41. Reading with `ReadFromJsonAsync` also refuses a non-JSON content type, so a cross-site `text/plain` form post cannot submit. A closed or limited route never parses the body.
Can the test fail? The builder's mutation (cap raised to 100 MB → the HTTP test fails) is consistent with the test's 200,000-character body sent with a `Content-Length`. I did not re-run the HTTP project. The chunked path is covered by code reading only.

## New findings

### N1. Should fix — server mode: "Today: accepted / dropped" is always 0 on the card sheet
`03 Prototype/src/clients/sync/meas-captures.ts` (the `surveyInfo` mapping in `measXFromServer`) builds `{made, renewed, last, accepted, refused, retiredAttempts}` with **no `day`**. `QrSurvey.tsx` line 133 shows the counts only when `i.day === s.clock.slice(0,10)`, otherwise 0. The server already filters the counts to today (`CardsAsync(…, today)`). So in the production build the sheet always reads "0 accepted · 0 dropped over the daily cap". That is the main flood signal of F4, and it never appears. The prototype tests run the demo handler, which sets `day`, so none of them can see this.
Fix expected: the loader stamps `day` (the date the server counted for, or the business date the figures belong to), or the sheet treats server figures as today's. Add a sync test: `measXFromServer` with `acceptedToday: 7, refusedToday: 2` → the sheet's markup shows "7 accepted · 2 dropped".

### N2. Note — "today" on the server is the UTC day
`QrSurveyService.CardsForAsync` and `TakeDaySlotAsync` use `DateOnly.FromDateTime(UtcNow)`. Between 00:00 and 05:30 hotel time the sheet's "today" is still yesterday's UTC day, and the cap resets at 05:30, not at midnight. This is documented in the DONE file; harmless, but worth one line of help text on the sheet.

### N3. Note — the retired-attempt counter is written outside a transaction and without an audit line
`NoteRetiredAttemptAsync` is a bare `UPDATE`. Anyone who holds an old card can raise "Old card tried" for that room, which is what it is meant to count. No data exposure.

## The switch, re-checked
* `meas.survey.qrPublic` is unchanged: `Flag(…, false)`, Owner approver (server), `default:false, ...OWNER` (prototype). The two new settings are also Owner-only. `MeasurementGateTests` expects `+ 9` Owner settings (3 from this lane).
* With the switch OFF, `GET /public/survey/status` returns `{open:false}` (address-limited). `POST /public/survey` uses one address-limit slot, then returns 404 "The survey is closed." **before the body is read** (`SubmitAsync` line 87). No token lookup and no write.
* The anonymous group still has only these two routes. `MeasSurveyCardsIssue` and the card figures stay behind `MapHccSecured` / the Owner-Manager role check in `CardsForAsync`.

## What I ran myself
* Prototype: `HCC_TEST_ONLY=sf3-qrsurvey node tests/run.mjs` → **81/81** pass on `128a3461`.
* Prototype mutations of my own (each restored with `git checkout`, nothing committed):
  - daily cap `>=` → `>` (one extra answer a day) → 1 fails (`FIX4`);
  - contact rule 10 → 11 digits → 1 fails (`NOTE 11`).
* Server (`Hcc.Meas.Tests`, filter `Sf3QrSurvey`, run through `tools\Invoke-Serialized.ps1`): baseline **18/18** pass. My own mutation moved the comment / score / consent check in `SubmitAsync` after the token lookup, which brings the old oracle back through the body checks rather than the key. It made **4 fail**, including `FIX1_a_valid_and_an_unknown_token_get_identical_results_for_every_check_that_can_refuse`. I restored the file with `git checkout` and committed nothing.
* Line endings: `git diff --stat 8e3e957b 128a3461` and the same with `--ignore-cr-at-eol` both give `36 files changed, 2514 insertions(+), 16 deletions(-)`.

## What I did not run or check
* `Hcc.Integration.Tests` (HTTP, about 17 minutes) was not re-run. The HTTP equality test, the body-cap test and the 429 test are the builder's runs.
* No full `npm test`, no `dotnet build Hcc.slnx` of my own beyond what `dotnet test` builds, no gate.
* Timing of valid vs unknown tokens: not measured.
* No browser: the confirmation, the figures and the print layout were not rendered; the QR was not scanned.
* The chunked oversized body was not sent; it is covered by code reading only.
