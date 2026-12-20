# APK v28 real-device report: Samsung Galaxy Tab A 8.0 (SM-T385), 20 Dec 2026

Branch `claude/dev28` (cut from `claude/sf3` `31fe57a2`). Tester only: no source changed, nothing built. APK files from `E:\Projects\HCC\Builds\2026-12-20b\`, the same ones the emulator report (`APK_v28_Emulator_Report.md`) used. Every adb call used `-s 747db86e`. Screenshots (only the cited ones) are in `device-v28/tab-a8/`.

**Counts (46 rows): 37 PASS, 3 FAIL, 6 NOT RUN.** Defects D28-T1 to D28-T10 (none S1/S2; five S3, five S4). V17-1 (window insets after rotation) was **not reproduced**.

**Another session touched the device.** From about 18:14 to 18:25 (device clock) the session `hcc-apk28` was also driving the tablet, against the task rule: two `am force-stop in.hcc.prototype` + relaunch (18:14:41, 18:15:06), an `adb forward tcp:9444` of its own, a Rs 100 cash receipt on folio HCC-1045 (Nisha Desai), role / theme / text-size changes, Android font scale 1.3 and back, and it left a folio print dialog open. It was stopped by the parent session at my request. Rows done before 18:14 or after 18:25 are undisturbed; I re-did every row I did in that window except the first-start measurement (done at 18:01, before it). Font scale read back **1.0**. I also ran `adb forward --remove-all` once in my first timing script (18:01); that may have dropped another session's forward then, and I did not do it again.

## Device (read at the start, before installing)
| Item | Value |
|---|---|
| Model | Samsung SM-T385 (Galaxy Tab A 8.0), Android 9 (API 28) |
| Screen | 800x1280, density 213 (1.331 dpr). In the app: **601 x 937 css px portrait**, **961 x 577 landscape** (status bar 32 px) |
| Storage | `/data` 10.9 GB, 3.4 GB free (69 % used) |
| RAM | 1.89 GB total, 0.95 GB available at start |
| WebView in use | **Google Chrome 138.0.7204.179** (`dumpsys webviewupdate`: current and preferred provider `com.android.chrome`). Android System WebView 74.0.3729.136 is installed but **disabled**, so the old-WebView risk does not apply today. It would apply if Chrome were disabled or lost its WebView role (the fallback is WebView 74). User agent `Chrome/138.0.7204.179` with `wv` |
| Chrome | 138.0.7204.179 |
| Android font scale | read **1.0** at the start, back to **1.0** at the end |
| Rotation | `accelerometer_rotation` 0, `user_rotation` 0 (portrait locked) at the start and at the end |

## Builds
SHA-256 of both APKs matched `SHA256SUMS.txt` (demo `eab1902d…0437`, server `06a20e51…ede550`). Demo: `in.hcc.prototype` versionCode 29; server: `in.hcc.prototype.server` versionName `28-server`. Both are installed and left in place.

## Method
Install with `adb install`; the debug WebView's devtools socket forwarded (`adb forward tcp:9333`) and read with a small Node CDP client (DOM facts, `getBoundingClientRect` sizes, console errors); taps with `adb shell input tap`/`text`/`keyevent`; screenshots with `adb exec-out screencap`. Some form fields were set through the DOM (marked "DOM"); taps and the soft keyboard were used where the check was about them. Demo clock 24 Oct 2026. Sizes are css px.

## Start-up (timed with force-stop, `am start`, then polling devtools for the sign-in text)
| Start | Time to sign-in screen |
|---|---|
| First start, app data cleared (`pm clear`), FY26 demo data generated | **13.9 s** (devtools socket up at 3.1 s) |
| Second start | **6.9 s** |
| Third start | **6.9 s** |
| Cold start, `am start -W` ThisTime | 5.4 to 5.6 s |
| Restart of a signed-in app after force-stop (back on Modules, role kept) | 8.8 s |
| Return after 10 minutes on the Home screen | 1.4 s, same process (pid 23033), role and page kept |

## Results
| # | Check | Result | Measured fact |
|---|---|---|---|
| 1 | Hash check and install | PASS | hashes match; `Success` |
| 2 | First start to FY26 data and sign-in screen | PASS | 13.9 s |
| 3 | Second start | PASS | 6.9 s |
| 4 | Console errors on start | **FAIL** | two `Error injecting safe area CSS: TypeError: Cannot read properties of null (reading 'style')` on each fresh start (seen on two starts), one unnamed `console.error Object` later; logcat: 0 `FATAL`, 0 `ANR`. D28-T9 |
| 5 | Sign in Owner (Sagar) | PASS | Modules home, 10 module tiles |
| 6 | Sign in Manager (Meera) | PASS | Modules home; portrait and landscape swept |
| 7 | Sign in Reception (Aarav) | PASS | Modules home (4 modules) |
| 8 | Which shell, portrait | **FAIL** (see D28-T1, T3, T4, T5) | the **tablet shell** (hamburger menu, breadcrumb, cards, no phone bottom bar) at 601 css px; no document-level sideways scroll (scrollWidth 601/601 on every page swept) but the top bar overflows and tables scroll inside their panel. tab-04, tab-07 |
| 9 | Which shell, landscape | PASS | tablet shell at 961 x 577; no overflow, one control under 48 px (the skip link, 37 px, hidden until focus). tab-05 |
| 10 | SF3: payment correction, Reception requests, Manager approves | PASS | Reception sees "Requested - a Manager or the Owner approves it. Reception alone cannot complete it."; Manager sees APR-1107 Pending with Approve 58x44 / Reject 60x44; toast "Payment type corrected - the books follow today". The Owner's own correction is approved in one step. tab-22, tab-23 |
| 11 | SF3: complimentary stay, Reception requests, Owner approves | PASS | folio shows "A complimentary request is waiting for a Manager or the Owner" and "Your own request - another authorised user must decide it"; after approval toast "Complimentary stay approved - the open nights now post at Rs 0" and note "Nights covered: 2 - value not charged: Rs 9,000 - posted by the night audit". Wording defect D28-T6. tab-32 |
| 12 | SF3: complimentary dialog fields | PASS | reason, "Applies from" select 48 px, buttons 255x48, text "the value not charged (Rs 4,500 a night) is kept as a memo" |
| 13 | SF3: a moved charge shows its words | PASS | laundry Rs 500 moved from folio A to B: lines "Moved to folio B - approved by Sagar" and "Reversal of the move to folio B"; folio A back to Rs 2,100; the toast "Charge moved to folio B". tab-39 |
| 14 | Split bill: open a company folio, set a per-night cap | PASS | folio B Sahyadri Infra Projects opened ("Folio opened"); routing saved with Rs 1,500: card reads "cap Rs 1,500 a night - limit Rs 2,00,000 - this folio Rs 3,150". Fields 48 px. tab-35 |
| 15 | Cap line pair when a dearer night posts | NOT RUN | needs the night audit (Close day) to post a night; the day cannot close (row 20) |
| 16 | Complete check-in (Ishaan Bose, HCC-1049, room 103) | PASS | six steps, tariff confirmation needs a tick (18 px checkbox, 24 px row, D28-T4), "Checked in" screen. tab-10 |
| 17 | Charge and payment on that folio | PASS | laundry Rs 500 + GST Rs 90 posted (charges Rs 590); Rs 200 cash receipt RCPT-1105 typed on the soft keyboard; "Confirm before posting" step |
| 18 | Check-out | NOT RUN | the dialog blocks: "Room nights not yet posted ... (0 of 2 posted by the night audit)" and "Credit balance - refund the excess receipt first". Correct by design; a check-out needs two Close days (arrivals, expenses, restaurant checks and the cash shift each to resolve) |
| 19 | Invoice preview | PASS | "Folio preview" renders a "Tax invoice - Not yet issued" page (HCC Demo Residency, CGST/SGST at 5 %), and it goes to the Android print preview (row 22). tab-30 |
| 20 | Close day with a blocker | PASS | "Close 24 Oct" disabled: "5 checks still blocking: arrivals resolved, room-night charges posted, expenses resolved, restaurant checks settled, cash shift reconciled. Open POS checks, key cards and the backup can be passed by an Owner or Manager with a written reason". Layout defect D28-T5. tab-18 |
| 21 | Report CSV export (Cash book) | PASS | the Android "Save or share cash-book-2026-10-11_2026-10-24.csv" chooser opens (Chat, Gmail, Quick Share, Bluetooth, Samsung Flow, WhatsApp Business, Wi-Fi Direct); Back closes it, the app is in front again. No "save to Files" entry was offered; nothing was sent. tab-40 |
| 22 | Print preview, open and close | PASS | "Print / save PDF" opens `com.android.printspooler/.ui.PrintActivity` in **1.3 s**; one Back returns to `MainActivity`; `matchMedia('print')` false, `<html>`/`<body>` class empty, window 601x937, the preview dialog still open and normal; no second Back needed. tab-30 shows the dialog (opened first by the other session, then repeated by me). One leftover `about:blank` WebView target titled "HCC Demo Residency" stays in the devtools list (as O28-1) |
| 23 | Search | PASS | Ctrl-K palette from the top-bar button: "close day" gives 3 results; Enter opens the page; the folio list's own search filters 1,279 folios |
| 24 | Theme dark | PASS (with D28-T2) | whole page redraws; the status bar stays light. tab-41 |
| 25 | Theme high contrast | PASS (with D28-T2) | tab-42 |
| 26 | In-app text 1.3 (Extra large) | PASS (with D28-T1) | root 18.2 px; home, Appearance page and the folio dialog fit, doc 601/601; the top bar chip block grows from 410 to 482 px. tab-44 |
| 27 | Android font scale 1.3 | PASS | `settings put system font_scale 1.3`: root 18.2 px, home screen fits (doc 601/601), top bar block 482 px; restored to **1.0** and read back. Only the Modules page was swept. tab-45 |
| 28 | Rotation with a modal open (V17-1) | PASS | folio dialog opened in portrait, rotated to landscape: dialog 66,16 to 896,561 inside a 961 x 577 window, its footer visible; rotated back with the dialog open: 601 x 937, dialog intact. V17-1 **not reproduced**. tab-46 |
| 29 | Status bar after rotation | PASS (bar present) | the bar is there in both orientations; its contrast is D28-T2 |
| 30 | Hardware Back on a page | PASS | Folios page -> Modules in one Back |
| 31 | Hardware Back in a modal | PASS | closes the modal, stays on the page |
| 32 | Hardware Back at the root | PASS | on Modules, five Backs did nothing: no exit, no prompt, the app stays (also seen by the other session). Observation D28-T10 |
| 33 | Away 10 minutes, return | PASS | Home at 18:33:32, back at 18:43:40: same process, signed in as Owner, same page, data intact |
| 34 | Kill and restart: saved state restored | PASS | `am force-stop` + start: signed in as Owner, Modules, back in **8.8 s**; Vikram Shah's folio B, cap and moved laundry all still there |
| 35 | Scroll a long list (Folios, 100 of 1,279 rows) for jank | PASS | 8 flings down and 4 up (scrolled 6,069 px): `gfxinfo` 260 frames, **23 janky (8.85 %)**, 50th 12 ms, 90th 16 ms, 95th 19 ms, 99th 23 ms, 0 missed Vsync |
| 36 | Memory of the app process | PASS (info) | `dumpsys meminfo`: before the 10-minute test TOTAL PSS 149.7 MB (Java 8.4, native 16.1, graphics 63.0, code 29.6 MB); after the restart, scroll and server APK 127.5 MB. The WebView renderer (`chrome:sandboxed_process0`) is a separate process of about 112 to 128 MB RSS |
| 37 | scrfix SF2: Owner digest is cards | PASS | rows `display: block`, table 567/567, doc 601/601. Under 48 px: a "Business date" select 102x44 and 33 radio buttons 16x16 (D28-1 of the emulator report, same). tab-47 not kept |
| 38 | scrfix SF3-SF5: Split bill, Make complimentary, Request correction at least 48 px | PASS | Split bill 57x48, Make complimentary 116x48, Request correction 255x48, Correct payment type 152x48, Record payment 94x48 |
| 39 | Whole folio and list screens: any control under 48 px | **FAIL** | folio dialog: all buttons 48 px; Folios list page: 213 of 219 controls under 48 (filter chips 44, row guest link and icon buttons 44, search field 44); checkboxes 16 to 18 px; breadcrumb buttons 16 to 38 px wide. D28-T4. The emulator report allows 44 px on the tablet layout; against the task's 48 px rule it fails |
| 40 | scrfix: Renew this card buttons | NOT RUN | the Room survey cards sheet opens (fits, 560/560, buttons 167x48) but no cards exist and the address / switch are not set, so there is nothing to renew; I did not change Master configuration |
| 41 | scrfix: Propose again | NOT RUN | needs a dismissed merge pair; Possible duplicates not opened |
| 42 | scrfix: toast close button 48 px | NOT RUN | toasts were read through a mutation observer, the close button was not measured |
| 43 | SF3: Rate back-test page | NOT RUN | not opened |
| 44 | Server APK installs, starts, shows the address screen | PASS | `28-server`; start `am start -W` 5.4 s; the first-run "Connect this device to the hotel server" screen appears at once (placeholder `https://hcc-server.local:8443`, both buttons disabled until an address is typed). tab-49 |
| 45 | Server APK refuses `http://` | PASS | typed `http://192.168.1.20:5000`: "Use an https:// address. This app never talks to the hotel server over plain http."; "Save and continue" stays disabled; nothing saved (the field resets on the next start). tab-50 |
| 46 | End state | PASS | both apps installed, demo app on the "Who is using this device?" screen (tab-51), font scale 1.0, rotation locked portrait as found, theme Light, text Default |

## Defects (none fixed)
| # | Sev | Defect | Emulator showed it? |
|---|---|---|---|
| D28-T1 | S3 | In portrait the top bar overflows: `topbar-right` is 410 px (Owner), 430 (Manager), 434 (Reception) wide in a 601 px window; the user chip ("Sagar - Owner") runs 13 to 50 px past the right edge and is cut off ("Sagar - Own"); at text 1.3 / font 1.3 it is 482 px. The breadcrumb is squeezed to initials ("M > F..."). The chip is the control for sign out and role preview. tab-04, tab-07 | No (the emulators are 412 or 1280 wide; 601 css px is new). Same finding by hcc-apk28 |
| D28-T2 | S3 | The Android status bar is painted `#FAFAFA` in every theme (also dark and high contrast) but the clock, wifi and battery are drawn **white**, so they are nearly invisible; the bar never darkens in the dark theme. Measured: no pixel of the clock differs from the bar colour. tab-05, tab-41 | Not reported before |
| D28-T3 | S3 | Tables are wider than the panel in portrait and scroll sideways inside it: Arrivals table 668 px in 567 px, so the "Start check-in" column is off screen until the panel is swiped; Folios table 829 px. Works with a swipe but the action is hidden. tab-07 | No |
| D28-T4 | S4 | Controls under 48 px: filter chips, list search field, folio row links and icon buttons 44; breadcrumb buttons 16 to 38 wide; checkboxes 16 to 18 px with 24 to 26 px labels (check-in tariff tick, Split-bill routing, digest radios); the guest-confirmation tick is hard to hit. Also text at 8 to 9 px at text 1.0 (`minFont` 8 on the Day closing page) | digest radios yes (D28-1); the rest not |
| D28-T5 | S3 | Day closing in portrait: the header button "Close 24 Oct" is clipped at its left edge ("e 24 Oct ->"), the seven-step rail is a strip cut at "3. C", and the page title area is cramped. tab-18 | No |
| D28-T6 | S3 | Wording: when Reception **requests** a complimentary stay the toast reads "Complimentary stay approved" while the request is still pending (the folio correctly says a Manager or the Owner must approve it). tab-32 shows the true approval toast | No (emulator runs were Owner) |
| D28-T7 | S4 | Report pages (Cash book): the header export buttons overlap in portrait, the left one is cut ("_, CSV" and "Excel" side by side); the table scrolls inside its panel. tab-40 | Not noted |
| D28-T8 | S4 | The folio-tab buttons ("A - Vikram Shah - Rs 100", "B - Sahyadri ... (company)") render in a much larger font than the other dialog buttons (about 20 px against 13 px) at text 1.0. tab-44 | Not noted |
| D28-T9 | S4 | Console errors on each fresh start: `Error injecting safe area CSS: TypeError: Cannot read properties of null (reading 'style')` twice (the native safe-area injection runs before `<body>` exists); one unnamed `console.error` object during the split-bill work. The page works. | Not noted |
| D28-T10 | S4 | Hardware Back at the Modules root does nothing at all (no exit, no "press again to exit"). The task cannot be left with Back; only Home or the recents key. Possibly intended. | Not noted |

Observation: the Android print dialog and the CSV chooser both worked; the page did not stay in print mode after Back (the old oddity V17 is not reproduced here either).

## Not run, and why
- Check-out, the invoice issue and the cap line pair on a posted night: both need two Close days; each needs arrivals resolved, pending expenses and restaurant checks settled and a cashier shift count. I did not walk that on the real tablet because it changes the demo clock and closes days of the tablet's data; the blocker row (20) is done.
- scrfix Renew card, Propose again, toast close, Rate back-test, QR survey page on a phone, Possible duplicates: not opened (rows 40 to 43).
- Android font 1.3 on pages other than the Modules home (folio, Day closing, reports): not swept.
- Roles Cashier, Supervisor, Accountant, Housekeeper and others; the Manager menu entry by entry.
- A real printer and a real "save to Files" path (no such target was offered in the chooser).
- The server APK beyond the address screen (sign-in, pages): as the emulator report, it needs the hotel server.

## State left on the tablet
Both apps installed; demo app on the sign-in screen, theme Light, text Default, font scale 1.0, rotation locked portrait. Demo data changed: Ishaan Bose (HCC-1049) checked in with a Rs 500 laundry charge and Rs 200 cash receipt; Ananya Rao's receipt corrected to UPI; Kabir Sen (HCC-1046) complimentary; Vikram Shah (HCC-1042) split to company folio B with a Rs 1,500 cap and a moved laundry charge; Nisha Desai (HCC-1045) Rs 100 cash receipt (by the other session); CSV not sent anywhere. No adb port forward of mine is left; the devtools helper process was stopped.
