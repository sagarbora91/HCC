# SF3 lane C2 `qrsurvey` — DONE

Built by a Sonnet session on `claude/sf3-qrsurvey` (cut from `claude/sf3` `8e3e957b`). Owner decision D-4 of 19 Dec 2026: **use the contract's default exactly** — the login-free route IS built now, per-room token, Master configuration switch default OFF, rate-limited, no personal data, comment at most 300 characters. Head commit, counts and the "not verified" list are at the end.

## 1. What was built

### Server (`08 Production`)
| File | What |
|---|---|
| `database/migrations/4988_meas_survey_token.sql` (+ lock entry, + `Hcc.slnx` line in its own `SF3-QRSURVEY` block) | table `meas.survey_token (property_id, room_id) PK, token VARCHAR(32) UNIQUE`, idempotent. The only migration (4989, 4990 unused). `meas.survey` itself is unchanged: still no column for a room, a name, a phone, an ID or a stay. |
| `src/Hcc.Operations/Meas/QrSurveyService.cs` (new) | the public submit + status rules, the card issue command, the Owner / Manager card read. |
| `src/Hcc.Api/Endpoints/QrSurveyEndpoints.cs` (new) | `GET /api/v1/public/survey/status`, `POST /api/v1/public/survey` (anonymous), `POST /api/v1/commands/MeasSurveyCardsIssue` (signed in). Mapped in `HccComposition.cs` (one line). |
| `src/Hcc.Contracts/Meas/QrSurveyContracts.cs` (new), `MeasCaptureContracts.cs` | `PublicSurveyRequest` (token + answers only; `[JsonExtensionData] Extra` catches any other member), status / receipt, card request / view; `MeasCapturesView` gets an optional trailing `SurveyCards` (Owner / Manager only, left out of the JSON for everyone else). |
| `src/Hcc.Application/Meas/QrSurveyPorts.cs`, `src/Hcc.Infrastructure.SqlServer/Meas/SqlSurveyTokenStore.cs` (new) | the token port and its SQL adapter. The capture ports (`IMeasGuestStore` …) were NOT changed, so no existing fake had to change. |
| `src/Hcc.Operations/Meas/GuestRules.cs` | constants `QrPublicSwitch`, `PublicCommentMax = 300`, `QrTokenMax = 5`, `QrIpMax = 30`, the closed / thanks sentences, `PublicSurveyProblem`. |
| `src/Hcc.Application/Configuration/MeasurementCatalogue.cs` | one new Owner-only boolean `meas.survey.qrPublic`, default **false** (Master configuration › Measurement reports). No migration: the settings hub stores only changes. |
| `MeasCaptureEndpoints.cs` | header comment updated; `GET /meas/captures` adds `SurveyCards` for Owner / Manager; `AddMeasCaptureModule` registers the QR services. |

### Prototype (`03 Prototype`)
| File | What |
|---|---|
| `src/features/services/QrSurvey.tsx` (new) | the guest page `GuestSurveyView` / `GuestSurveyPage` (phases loading, closed, form, sending, thanks), `surveyTokenFromHash`, the production adapter (`fetch` of the two public routes) and the demo adapter, and the staff modal `MeasSurveyCards` (make the missing cards, renew one room, print the sheet through `printDocument`). |
| `src/features/services/SurveyEntry.tsx` (new), `src/main.tsx` | an address ending `#/survey/<token>` mounts the guest page INSTEAD of the app (no sign-in screen, no shell, no staff data). |
| `src/features/services/SurveyForm.tsx` | exports `SCORES` and `Scale` so the page reuses the staff form's questions (no new questions). Staff behaviour unchanged. |
| `src/domain/qr.ts` (new) | a small QR encoder (byte mode, level L, versions 1-6, up to 134 bytes) because no package may be added. |
| `src/domain/streams/services.ts`, `measure.ts`, `measure-types.ts`, `services/mock/handlers/meas-guest.ts` | constants, `gsvPublicSurveyProblem`, `gsvTokenRateLimited`, the hub definition of the switch (default false, Owner only), commands `MEAS_SURVEY_PUBLIC` (the guest's command) and `MEAS_SURVEY_CARDS_ISSUE` (Owner / Manager); optional slice fields `surveyTokens`, `surveyHits`. |
| `src/clients/sync/meas-guest.ts`, `meas-captures.ts` | `MEAS_SURVEY_CARDS_ISSUE` -> `MeasSurveyCardsIssue`; the loader turns `surveyCards` into `surveyTokens`; `MEAS_SURVEY_PUBLIC` is listed as unmapped (the production page posts the anonymous route, not a staff command). |
| `registry` | `SurveyRegister.tsx` registers modal `meas-survey-cards`; `navmap.ts` one quick action "Room survey cards (QR)" (Owner, Manager); `styles/v22-fixes.css` block `SF3-QRSURVEY` (tokens only). |
| `tests/stream-sf3-qrsurvey.mjs` (new) | 19 tests `[SF3-QRSURVEY]`. |

## 2. The switch

`meas.survey.qrPublic` — Master configuration › Measurement reports, Owner only, **default OFF on prototype and server** (pinned by tests on both sides, and the prototype test reads the C# source for the literals). While OFF, or while the survey item `meas.guest.survey` / its pack / its module is off, or when no property exists: `POST /public/survey` answers **404 "The survey is closed."** and stores nothing; `GET /public/survey/status` says `{open:false}`; the guest page shows "The survey is closed.". The desk entry (`via desk`) and the signed-in `MeasSurveyAdd` path are untouched and work with the switch OFF.

## 3. The token scheme

* One token per room, 128 random bits, 22 characters base64url (`RandomNumberGenerator`), stored in `meas.survey_token` (unique). Plain text in the table so a card can be reprinted; it opens nothing but the survey of that room.
* Made by the Owner / Manager command `MeasSurveyCardsIssue` (creates the missing ones, optional `rotateRooms` renews named rooms; the old card then behaves as an unknown token). Prototype twin `MEAS_SURVEY_CARDS_ISSUE`.
* The QR payload is `<hotel address>/#/survey/<token>`; the staff card sheet takes the address from the browser it is opened in, so the sheet must be opened at the address guests will reach (the hotel server's own name on the hotel network).
* The token is looked up against the room table only to get the room TYPE. The answer stores the room type (the column the desk form already fills), never the room number, token, stay or person.
* No expiry (the brief's "check-out + 3 days" cannot hold for a printed card that stays in the room; see "Defaults"). Renewing a card is the way to retire one.

## 4. Security points, one by one

1. **No read of hotel data.** The public route reads `meas.survey_token`, `inv.room`, `inv.room_type` (one lookup) and writes one `meas.survey` row (`SurveyExists` + `InsertSurvey`). The status route returns only `{open}`. No public GET returns a room, a card, a count or a setting (the integration test probes `/public/survey/rooms`, `/cards`, `/<token>`, `/meas/captures`, `/meas/survey-cards` anonymously: 404 / 401). A source test pins that the lookup SQL contains no `reservation|stay|guest|folio|bill|charge|customer|booking`, and that the public code path calls neither `SurveyBookingAsync` nor `QrSurveyTimesAsync`.
2. **Never reveals whether a room is occupied or who stays in it.** Occupancy is never read. A token of an occupied room, an empty room, an unknown token and a malformed token all get the same `200 {"ok":true,"message":"Thank you. Your answers were received."}`; the integration test compares the bodies byte for byte.
3. **No caller-chosen room or stay id.** The body type has no member for either; any extra member is refused (`MEAS_ID_DATA`, 422) instead of being ignored (13 member names tested on the service, 7 over HTTP). `reservation_id`, `entered_by` and `channel` are always NULL on a public row (SQL assertion).
4. **Same answer for an unknown token as for a valid one.** Yes (point 2). The same holds for refusals that depend on the body (301-character comment, personal data, bad score, no consent: 422 whatever the token) and for the rate limit (the bucket is keyed on a hash of whatever was presented, valid or not, so an unknown token runs out at the same attempt as a valid one; the HTTP test asserts the same attempt count). *Residual:* a valid token goes through the command runner (one transaction), an unknown one does not, so response time differs by a few milliseconds; not masked. With 128-bit tokens and 30 attempts per address per 10 minutes this is not a practical oracle.
5. **Rate limits** (the web-booking `PublicRateLimiter`, in memory, restart clears it like the booking site): 5 attempts per presented token per 10 minutes (6th = 429 + `Retry-After`, message "Too many answers just now. Please wait a few minutes and try again.") and 30 attempts per client address per 10 minutes (also on the status route). An attempt that fails validation counts. The existing hotel-wide `GuestRules.RateLimited` (10 QR answers per 10 minutes, DB-based) is NOT applied to the public route, because a refusal that depends on the table would tell a valid token from an unknown one; it stays on the signed-in `via qr` path.
6. **Hotel network only.** The internet-facing booking listener only passes `/api/v1/public/booking/*` (`HccListeners`), so `/public/survey` is not reachable on it.
7. **No personal data.** No member for it; extra members refused; comment at most 300 (trimmed first), refused when it looks like an ID number (`GuestIdRules`, same as the desk form); consent required. The audit line is `<client id> · survey via qr · overall n/5 · recommend n/10`: no token, no room, no room type, no comment; the audit principal is the existing public actor (2,000,000,000).
8. **CSV formula guard.** The comment is stored as typed (append-only table); the guard applies where text leaves as CSV, which is unchanged (`CsvFormula`, `csvSafe`). Prototype test: a comment `=HYPERLINK(...)` is kept and `csvSafe` prefixes the apostrophe.
9. **Idempotency.** The page sends an `Idempotency-Key`; the same key replays the same answer (one row). Without a header the server generates one.
10. **Staff side.** `MeasSurveyCardsIssue` is Owner / Manager (Reception, Housekeeping refused, MEAS_OFF first while the item is off). Cards are read only by Owner / Manager through the existing `GET /meas/captures` (no new GET, so no loader / role-read fixture change). Turning the switch on is `SetSetting`, Owner only (Reception refused over HTTP).

## 5. Defaults I chose (the brief or contract was silent or conflicting)

* **Token never expires**; renew per room instead (brief said check-out + 3 days; a printed room card cannot do that).
* **Signed-in `via qr` path is not gated by the new switch** (brief item 3 said "switch-gated"): gating it would change what the existing tests and the staff form do; the owner's rule is that the route which is OFF is the public one. It keeps its own existing rate limit and the 500-character comment limit.
* **Public comment limit 300, signed-in paths stay 500.**
* **The prototype's public command counts an attempt only when it passes validation** (a refused command rolls the demo state back); the server counts every attempt. Same refusal codes and words, different counting of failed attempts.
* **Guest page in the demo build** runs `MEAS_SURVEY_PUBLIC` on this device's saved demo state (the demo needs some user for `execute`; the handler checks no role and records nobody).
* **Prototype refusal codes:** closed = `NOT_FOUND` "The survey is closed."; rate limit = `RESTRICTED` + reason `MEAS_RATE_LIMIT` (the server answers HTTP 429 `UNAVAILABLE`, the existing prototype error type has no `UNAVAILABLE`); validation reasons identical on both sides.
* **QR level L, versions 1-6** (up to 134 bytes of address); a longer address shows a text note instead of a code.

## 6. Existing tests changed (all because of this lane's two new prototype commands and one new setting; none weakened)

| File | Change | Why |
|---|---|---|
| `08 Production/tests/Hcc.Meas.Tests/MeasurementGateTests.cs` (`Definitions_are_owner_only_and_valid_keys`) | expected count `6 + 56 + 14 + 6` → `+ 7` | one more Owner-only "other" setting, `meas.survey.qrPublic` (D-4) |
| `03 Prototype/tests/stream-rbac-matrix.mjs` | two entries in `CMDS`: `MEAS_SURVEY_CARDS_ISSUE` (OWN MGR) and `MEAS_SURVEY_PUBLIC` (all demo users, no role check by design) | "every command in the registry has a documented role set" |
| `03 Prototype/tests/sync-meas-captures.mjs` | mapped MEAS commands `23` → `24` | `MEAS_SURVEY_CARDS_ISSUE` is mapped to `MeasSurveyCardsIssue` |

The first full `npm test` run showed these as 12 failures (3616/3628); after the three edits the run is 3628/3628.

## 7. Mutation checks (disable the guard, see the test fail, restore; nothing committed from them)

Prototype (`HCC_TEST_ONLY=sf3-qrsurvey node tests/run.mjs`):
| Mutation | Result |
|---|---|
| P1 closed check removed | 2 tests fail (switch OFF; item off) |
| P2 per-token limit removed | 2 fail (token limit; unknown-token limit) |
| P3 extra-member refusal removed | 1 fails (personal data) |
| P4 comment limit 300 → 500 | 3 fail (comment; literals pinned vs server; page `maxLength`) |
| P5 unknown token refused instead of same thanks | 4 fail |
| P6 ID-number guard skipped on the public path | 1 fails |
| P7 `booking` stored on the row | passes: **equivalent mutant**, `booking` is already refused as an extra member before the row is built (P3 removes that refusal and the personal-data test then fails) |
| P8 cards issued by any role | 1 fails |
| P9 switch default ON in the hub | 12 fail |

Server (`dotnet test tests/Hcc.Meas.Tests --filter Sf3QrSurveyServiceTests|MeasurementGateTests`, all in one lock hold):
| Mutation | Result |
|---|---|
| S1 switch ignored | 1 fails |
| S2 per-token limit removed | 1 fails |
| S3 per-address limit removed | 1 fails |
| S4 unknown token refused | 3 fail |
| S5 extra members accepted | 1 fails |
| S6 comment 300 → 500 | 2 fail |
| S7 item / pack / module gate ignored | 1 fails |
| S8 cards for any role | 1 fails |
| S9 catalogue default ON | 1 fails |
| S10 room type dropped from the stored row | 2 fail |

## 8. Tests run (exact counts; all heavy jobs through `tools\Invoke-Serialized.ps1`)

| Check | Result |
|---|---|
| `npx tsc --noEmit` (`03 Prototype`) | clean |
| `npm test` | start of lane 3609 (given for this base); **end 3628/3628** (4 processes, 40 async) = +19 new `[SF3-QRSURVEY]` tests |
| `npm run build` / `npm run build:production` | both exit 0 (`dist/index.html` 5097 KB, `dist/production/index.html` 5417 KB) |
| `dotnet build Hcc.slnx` | **0 warnings, 0 errors** (at the final head, after the line-ending fix, 0 / 0 again) |
| `dotnet test tests/Hcc.Meas.Tests` | **209/209** (start 197, +12 `Sf3QrSurveyServiceTests`) |
| `dotnet test tests/Hcc.Integration.Tests` | **113/113** (start 111, +2 `Sf3QrSurveyTests`, real composition on `.\SQLEXPRESS`, 16 min 45 s) |
| also run: `Hcc.Platform.Tests` (migration lock) / `Hcc.Architecture.Tests` | 84/84 / 3/3 |
| also run: `Hcc.Configuration.Tests` | **46/47: 1 failure that is NOT this lane's**: `FeatureGateHttpTests.Gated_command_routes_are_exactly_the_listed_ones…` expects the list `…ProposeCustomerMerge…` but the server now also has `DismissCustomerMergePair` (lane A3 `smallfix`, `CustomerCommands.OpDismiss`, in the base `8e3e957b`). My routes are not module-gated, so they do not appear in that list. The stage-A merge check ran ten projects and did not include this one. **Orchestrator: fix in the lane that owns it or in a small follow-up; I did not touch it.** |
| `git diff --stat 8e3e957b HEAD` vs `--ignore-cr-at-eol` | identical (34 files incl. this file, 1599+ insertions, 15 deletions; the figures in this line were taken before this file was added). An earlier head had changed 9 line endings in `HccComposition.cs` (my edit tool); restored byte for byte, one added line only. |

Not run, by the instructions: `dotnet test Hcc.slnx`, any gate, any emulator, installers.

## 9. NOT verified (plain list)

* **The QR code was never scanned with a phone camera.** `src/domain/qr.ts` is checked against an independent decoder written in the test (format bits, un-mask, de-interleave, Reed-Solomon syndromes, byte-mode parse; it recovers the address, and a damaged code does not decode), the standard worked-example Reed-Solomon codewords and the eight level-L format words. That is strong evidence, not a scan. Please scan one printed card on a real phone before the cards are printed in bulk.
* **The guest page WAS rendered**, but only as the component in a bundled test page at 360 px in the built-in browser (the `form` phase): no horizontal scroll (scrollWidth 360), 37 buttons all >= 48 x 48 px, smallest text 16 px, only a textarea (maxlength 300) and a checkbox as inputs. The closed and thank-you phases are checked as markup in tests. **I did not open the built app at `#/survey/<token>` in a browser** (the preview pane drops the address hash on load), nor on a phone or the tablet, nor through the real server in a browser. The route switch in `main.tsx` is covered by the `surveyTokenFromHash` test only.
* The staff card sheet (`MeasSurveyCards`) is covered by markup tests (one card per room, QR image, address, open / closed note); the print layout was not looked at, and no card was printed.
* The production page was not driven against the real server in a browser. The server side is covered over HTTP by `Sf3QrSurveyTests` (anonymous client), and the page's `fetch` adapter (`serverSurveyApi`) has no automated test of its own.
* Timing equality of valid and unknown tokens (see point 4.4): not measured, not masked.
* The in-memory rate limiter resets when the service restarts (same as the booking site).
* The hotel's real address / certificate: the QR carries whatever address the staff browser has open; the hotel's network name and HTTPS setup were not part of this lane.
* The Master configuration screen was not opened in a browser to see the new switch row (it is covered by the hub definition tests and the HTTP `SetSetting` test).
* No emulator, no APK. The phone Android wrapper is untouched.

## 10. For the owner / orchestrator before go-live

1. The Owner turns on Master configuration › Measurement reports › "Guest QR survey page accepts answers without a sign-in" (default OFF).
2. The Owner / Manager opens "Room survey cards (QR)" (quick action, or the search palette) **at the hotel server's address**, taps "Make the missing cards", prints.
3. Scan one card before printing the rest.

## 11. For the CA / open questions

* For the CA: nothing (no money, no tax).
* Open question for the owner: should a renewed card keep working for some days? (Today the old card stops at once.)

## 12. Shared files touched (appended or one-line edits)

`08 Production/Hcc.slnx` (own `SF3-QRSURVEY` block), `database/migrations.lock.json` (via `--add`), `src/Hcc.Api/HccComposition.cs` (one line), `MeasCaptureEndpoints.cs`, `MeasurementCatalogue.cs`, `MeasCaptureContracts.cs`, `GuestRules.cs`; `03 Prototype/src/app/navmap.ts` (one quick action), `src/styles/v22-fixes.css` (own block), `src/domain/streams/measure.ts`, `measure-types.ts`, `services.ts`, `src/services/mock/handlers/meas-guest.ts`, `src/main.tsx`, `src/features/services/SurveyRegister.tsx`, `SurveyForm.tsx` (two `export`s). No phone-layout file watched by `[FIT]` was changed (no `FROM_MAIN` line needed; the `[FIT]` test is part of the green 3628). `node_modules` junction untouched; nothing deleted.

## 13. Contract / brief paragraphs that are now out of date (not edited, as instructed; for the orchestrator)

* Contract §3 C2 row says migrations 4986-4988; §5 reserves 4988-4990: the lane used **4988 only**. The row's file list gains the new files `QrSurveyService.cs`, `QrSurveyEndpoints.cs`, `QrSurveyContracts.cs`, `QrSurveyPorts.cs`, `SqlSurveyTokenStore.cs`, `SurveyEntry.tsx`, `src/domain/qr.ts`.
* Contract §9 D-4 and the brief ("route BLOCKED", "token expires at check-out + 3 days", "signed-in path switch-gated"): D-4 is answered (19 Dec 2026, default as written); the token does not expire (renew a room's card instead); the switch gates the public route, not the signed-in `via qr` path.
* Contract §7 C2 "the 6th submission in the window from one token is refused" is built as written (5 per token per 10 minutes).

## 14. Decisions proposed (reserved DEC-324 - 325; for the orchestrator to enter, not entered here)

* **DEC-324 (owner decision D-4, 19 Dec 2026).** The guest QR survey page posts through ONE login-free write route on the hotel network, `POST /api/v1/public/survey`. It is controlled by the Owner-only Master configuration switch `meas.survey.qrPublic`, default OFF on prototype and server; while OFF (or while the survey item is off) it answers "The survey is closed." and stores nothing; the desk entry and the signed-in path are unaffected. It is rate limited (5 answers per room token and 30 attempts per client address per 10 minutes, the web-booking limiter), accepts and stores no personal data (no name, phone, e-mail, ID, room or stay; an ID-looking comment is refused), and the comment is at most 300 characters. Answers land in `meas.survey` with source `qr` and the room type only.
* **DEC-325 (token scheme).** One printed card per room carries a 128-bit random token (`meas.survey_token`, migration 4988) that identifies the ROOM only, never a guest or a stay; it does not expire; the Owner / Manager makes the cards and renews a room's card to retire the old one. An unknown or retired token receives exactly the answer a valid one receives (HTTP 200, the thanks text) and nothing is stored, and is rate limited like a valid one, so the route cannot be used to find out which tokens or rooms exist or whether a room is occupied.

## 15. Summary

See the final message of the session: head commit, counts, what was not verified.
