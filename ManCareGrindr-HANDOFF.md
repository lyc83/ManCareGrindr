# ManCareGrindr handoff

Context that is not in the code. The other agent already has the source. Do not re-derive any of this from guesses. The user will paste portal HTML and DevTools captures. He runs DDL himself in SSMS. Ask for DDL instead of working around a missing column.

## What this is

Windows Forms VB.NET app, run only at HQ. It claims managed-care visits that the clinic EMR Julius has already written into `med.ManagedCareClaim`. It is internal to his clinic group. Not a product, not multi-tenant, not a website.

Live schemes today: MHC (`01A`–`01K`) and FHN. He intends to add 02 Alliance, 04 Parkway Shenton, 05 IHP, 06 Adept. Do not build those until he says so. IHP and Parkway Shenton will need the same email-OTP path FHN already has.

`Form1` is the live UI. `Grindr.vb` was orphaned and he deleted it. Nothing should reference it.

He playtests against the real insurer portals on his own machine, often one worker, current month, MHC. He watches the Chrome windows. A change that looks right but steals the desktop is a failure.

## How he wants the code shaped

- One `IClaimHandler` per insurer family. Factory by scheme number. MHC and FHN handlers exist. `ManagedCareClaim.Process` is the claim. The handler does portal work.
- `SearchType`, `SelectPatientResult`, and `ClaimResult` live only in `ClaimResults.vb`. If they are also declared in `IClaimHandler.vb` the project does not compile.
- Login parameter is named `loginInfo`. VB rejects a parameter with the same name as the function.
- A loop variable must not be named `searchType` because that clashes with the `SearchType` enum. The code uses `sType`.
- There is no `ManagedCareVisitId`. The portal visit number is `TPAID`.
- `ChangeScheme` sets the new scheme, writes `Remarks = "Changed From {old}"`, clears `DoneBy` and `DateClaim`, and saves. Those rows must show as Waiting in the viewer, not Failed.
- `MarkClaimDone` must run even when `DoneBy` already has a value. This app is the claimer now and it overrides whatever was there. Skipping the save because `DoneBy` was set is why a batch of successful claims had no `DoneBy` and no `DateClaim`.
- Connection string is `connPROD` only. He told us to delete `connHQ` and `connDB`. A whole visit-id log silently wrote nowhere because the code used `connHQ`.
- Files he opens in the Grok side pane must be UTF-8 with BOM and CRLF. Without that the pane shows an icon instead of source.
- End each change with the list of files touched.
- `Sleep(n)` on `AspenChrome` is deciseconds. `Sleep(1)` is 100 ms, `Sleep(10)` is 1 second.

## MHC portals, from observation

Login once per clinic to `01A` only. That session covers `01A` through `01K`. Moving between them is `SwitchMHCScheme` (`SwitchSystem.ec`, then the target URL). Do not log in again per subscheme. Login of the open workers should be parallel. A plain `For Each` made four clinics log in one after another and he noticed.

He has about 24 clinics, StoreIDs through 28. Store 99 is not a clinic. Omit it from the viewer store list. Sort that list by StoreID.

Known hosts:

- `01A` and most of the `01` family: `www.mhcasia.net/mhc/`. Hex `clinicId` like `176f00bc9581`.
- `01B`: `www.pcpcare.com/pcpcare/`. Drug submit and visit list are under that host. Visit list form action `ClinicIECAvivaEmpVisitListSubmit.ec`.
- `01C`: `www.myglobalbenefit.com/`. Same Aviva-style list, form action `ClinicIECAvivaEmpVisitListSubmit.ec`.
- `01D`: `www.mhc-imedicare.com/income/`. `clinicId` is `SGP001205`, not hex. Claim page `ClinicEmpVisitAddSubmit.ec`. Drug popup `ClinicSelectDrug.ec`, results post to `ClinicSelectDrugSubmit.ec`.
- `01G`: AIA wording. "Add AIA Visit" rather than "Add Normal Visit".
- `01I`: `phi.mhcasia.net/phi/`. There is no NRIC in this portal. The Patient NRIC box must be filled with `MemberID`.

CSRF: several list pages redirect to login with "csrf detected" if `OWASP_CSRFTOKEN` is omitted. Take the token from the page you are already on.

When the portal says to submit under another system (PHI, QBE Primary Care, PCPCare, MHC Medical Network), do not fail the claim and do not keep a special-case remark. Change the scheme on the claim, save without marking it, switch that worker to the named portal, finish the claim, switch back, continue the queue.

## Workers and the control panel

He will not open 24 Chrome windows. Default 6 workers, minimum 1, maximum 12. A job is one clinic plus one scheme, with its pending claims. Hand out largest remaining job first.

APPLY is the moment the Chrome windows are created, moved, or destroyed. Do not open them on form startup.

MHC and FHN buttons are toggles, not "start claiming" buttons. He picks the month and MHC or FHN before the worker buttons mean anything. PLAY and STOP sit under the worker chips, each half the group width. They stay disabled until month, insurer, and APPLY have all happened.

CLAIM vs INGEST is a toggle on the worker panel, enabled only while every worker is paused or stopped. Flipping it refreshes the clinic counts if the queue was already loaded.

Window tiling, on the monitor the workers use:

- 1 full screen
- 2: one row, two columns
- 3: one row, three columns
- 4: one row, four columns, overlapped
- 5: 3 over 2
- 6: 2 rows of 3
- 7: 4 over 3
- 8: 2 rows of 4
- 9: 3 rows of 3
- 10: 4-3-3
- 11: 4-4-3
- 12: 4-4-4

Every time the column count is 4, those windows overlap. At 3 across they must not overlap. Width of a 4-across window is the width it would have had at 3 across. Rows split the screen height equally. No gaps. Form1 itself goes on the other monitor, its bottom-right corner on that monitor's bottom-right corner.

PAUSE waits until the next claim boundary, then holds. PLAY continues whatever the control panel currently says. It does not resume a stale instruction. STOP stops at the next claim boundary, turns that worker pink, and once all have stopped, closes the drivers and exits the program. The worker panel was failing to re-enable after a single worker had fully paused. That bug was real.

Increasing workers keeps the workers that are mid-job logged in and on that job. New workers take the next jobs. Decreasing workers closes the extra drivers and puts those clinics back into the queue at the rank their remaining claim count deserves. Not at the front.

Clinic chips: five across, full width of the queue group. The big number is claims left. The small number is the original total, which is why the chip was ranked where it is. The bar scales to claims left, not to the original total. Do not show a rank number. Title is `{clinic code}   {left} claims`. Badge is 50×30, its top-right corner flush with the chip's top-right. Active job badge is yellow. A finished job's badge stays, in a very light grey, so he can see who did it. Do not mark a chip "Next". There is only one next job, and he does not want that highlight.

Queue header is large: queue, and claims left. A second label, same size, regular weight, right-aligned: `{done this run} done in {time} ({per minute to 2 dp} / min)`.

Fonts are Source Sans Pro, including the viewer. Click-drag is on every control that does not itself do something. The form is borderless.

While a queue is running the form must stay movable and the labels must update. An early version froze the UI and updated one shared label. Status is per worker, not one global patient name. He later asked to drop the patient name from the worker chip and keep `ClinicCode  Scheme  done/total`.

## Claim viewer

Opened from the main form. Centered on the screen, not on Form1. Later he moved it to the right edge of that screen, 50 px in. Height about 80% of the screen. Width follows the fixed columns. Esc closes it. Source Sans Pro, dark blue title bar, bold title.

It is for seeing successes and for working failed or visit-id-less claims. Inactive rows are excluded. A remark that starts `Changed From` is Waiting, not a failure. "No VisitID" is the status text, not "No visit".

Columns, in order: Store, Scheme, VisitDate (`DD-MMM-YY`, centered), NRIC (centered), MemberID (centered, about the width of NRIC), PatientName (narrow; overflow on hover only), Amt, TPAID, Status (bold), Remarks. Remarks are single-line. Full text on hover. Do not wrap rows. That made the grid take 5–6 seconds. Double-buffer the grid. Claim time on the Done hover is `HH:mm:ss`, and the hover must not say "Claimed".

Multi-select is on, with one current row. He runs bulk actions on the selection and single-claim actions on the current row.

Double-click copies only these cells: NRIC, MemberID, PatientName, Amount, TPAID, Remarks. Double-click on Store copies the ClaimId. Every other column copies nothing.

RESET CLAIM is only legal on Failed rows. It clears `DoneBy`, `Remarks`, and `Amount`, then reloads the current filter. Refusing a non-failed row is a message and a return. The failure text is worth keeping, so log it to its own table before the reset. He will run the DDL.

There is a column and a filter for "this claim would be picked up by a worker". Failed rows that still had `DoneBy` null were being queued again forever. `SelectPatient` failures must set `DoneBy` or they will be spammed back onto the queue. He noticed "No Selectable Active Scheme" doing exactly that.

Store dropdown: StoreID order, no store 99.

LOAD CONTEXT opens one temporary Chrome, only one. It sits against the left edge of the viewer, same size as the viewer. It logs into that claim's clinic on MHC and switches to that claim's scheme, then goes as far as Add Normal Visit and the first search. It stops before the patient row is clicked. This is so he can finish a stubborn claim by hand without logging in.

WATCH CLAIM is dark green and only runs on a Failed MHC claim. The dropdown is the stage to fast-forward to: Select patient, Procedures, Drugs, Submit. Drugs is one entry, not one per line. Same for procedures. On that stage it PAUSES. It does not stop and it does not skip the stage. STEP does the paused stage and pauses at the next one. RUN continues to the end. STOP aborts the walk, hides the bar, leaves the grid unsaved, re-enables WATCH CLAIM and LOAD CONTEXT, and sends that Chrome to `about:blank`. STOP must also clear the hourglass immediately (`UseWaitCursor` and `Cursor.Current`). That cursor line was not in the zip he handed over. The fast-forward-then-pause behavior was in `ClaimWatch`. The older "stop short and end the claim" behavior was rejected.

## Visit numbers

`TPAID` is filled by reading View Submitted Visits, not by scraping the edit page after save.

Search order, for every scheme except `01I`:

1. Patient NRIC box, value = NRIC.
2. Patient NRIC box, value = MemberID. This works on more than `01I`. His cat pointed this out, and it was right. MemberID is a general alternate key in that box.
3. If both miss, load the visits for that date and name-match inside the result set. Do not search the portal with one fixed name string. Reordered names never match that way.

`01I` skips step 1. There are no NRICs. Step 2 is the search.

When the same person has two rows on the same day, one labelled Visit and one labelled Lab, take the Visit.

A trial over already-known TPAIDs matched 34/34 with `Sleep(1)`. He said not to add rate limiting on this path.

`01B` and `01C` came back `none` for every row while the list on screen clearly showed visit numbers. The probe was posting to the MHC list URL. Those two portals have their own list submit URLs, on `pcpcare.com` and `myglobalbenefit.com`. The form action on the list page is the URL. The row markup is an `<a>` to `ClinicIECAvivaEmpVisitEdit.ec` with the visit number as the link text.

Name matching has to survive Singapore clinic data: Chinese names with an English name inserted, initials, `@` aliases, text in parentheses, and Filipino given/middle/family order swapped. `Xu Rui Qin Mary` and `XU RUIQIN` are the same person. `Reyes Adeline Garcia` and `ADELINE GARCIA REYES` are the same person. An exact string search will not get the second pair. Pull the day's rows, then compare token sets.

Logging goes to `mnc.MHCVisitId` through `connPROD`. He wants the note column wide enough for a real reason (`nric`, `member`, `name`, `none`, and the actual miss), not a one-word stub. He said there is no unique index to trip over. He dropped the trial table on purpose. Do not recreate a second log table beside the real one.

## Drugs

The popup is what made the PC unusable. ChromeDriver pulled the selector window forward on every drug. `LockSetForegroundWindow` was tried and removed. He said it did not work. Do not put it back.

The probe posts to the selector's `Submit.ec` from the claim page, parses `doSelect(...)`, and prices the row by calling `CheckAuthorize.ruleMSNonTeleconsult` in a hidden iframe whose scripts are loaded from that submit URL's own host. Loading them from `mhcasia.net` on a `pcpcare` or `myglobalbenefit` page produced `Cannot read properties of undefined (reading 'ruleMSNonTeleconsult')` and a null factor. After the iframe used the submit host, `01B` and `01C` priced.

Write the returned price into the claim row in JavaScript, then call `doDrugQuantityChange(row)`. Without that call, PHI leaves `drug_amount` blank even though the code and quantity are filled. `MaxQty = -1` means there is no maximum. Do not cap the quantity at -1.

A probe may be written only when the note is `priced` or `multiplier off`, diagnosis check is off, formulary is 3, 4, or 7, there is exactly one hit, eligible is Y, and the code, min qty, and min unit price are present. A priced row with no written price is not writable. Anything else falls through.

Substitutes are the real catalogue misses. The table is `mnc.MHCAlternateDrug` (`DrugName`, `AlternateName`, `Sort`, `Inactive`). `Sort` is the order to try them. There is a matching procedure table and a Substitutes screen styled like the viewer. The substitute replaces the original drug completely. Probe it. Do not open the popup just because the original code missed. The popup remains the path for an unknown failure. High-volume names that already have substitutes include NORGESIC, FLUIMUCIL, MAC-EXTRA, ZYRTEC, CELEBREX, IMODIUM, MOTILIUM, TELFAST D, LIPITOR, NEUFLO. Names he was still missing substitutes for, as of the last count: DHASEDYL SYRUP (the worst), ZIMOR, KETOPROFEN 30MG PATCH, dried ivy leaf / PROSPAN, oral rehydration salts, chlorpheniramine, MICARDIS, SPASMOLIV, ADEZIO.

Search rule he settled, which was not yet in the zip:

1. If there is a DrugCode, search Code / starts with. Keep the hit only when the returned code is exactly that code. Do not require the name to match. MHC renames drugs and leaves the code alone, and a name search then breaks.
2. If that returns nothing, search Name / contains, and keep an exact name hit.
3. A substitute has no code, so it starts at step 2.

`keyType=E` (exact) is what the probe was sending. It returned `hitCount 0` for `TABMACE4338` even though the popup found that same code with Code / starts with, and found it again with Name / contains. `S` is starts with. `C` is contains. Confirm the option values if a portal disagrees. The labels on `01D` were "starts with" and "contains".

`clinicId` must not be parsed with `[0-9a-f]+`. That drops `SGP001205`. The working pattern is `clinicId=([^&"'\s]+)`. He confirmed that fix. An entire visit's drugs, including every substitute, had `hitCount 0` for that reason and no other. The post URL was already the right `ClinicSelectDrugSubmit.ec`.

The probe has no `Sleep`. About two seconds per drug on a successful write is the search POST plus the multiplier call. The popup path does sleep: open selector `Sleep(1)` and `Sleep(6)`, after Search `Sleep(3)`, after the click `Sleep(5)`. That is 1.5 seconds plus the tab switch, which is why a fallback feels like two seconds, and each extra substitute search adds another `Sleep(3)`.

On `01D` the selector field names are indexed: `drug_drugCode[0]`, not `drug_drugCode`. The write script already accepts a name or a name starting with `name[`. If a write fails only on `01D` after the search succeeds, look there.

`mnc.MHCDrugProbe` is the learning table. `Path` is `write` or `fallback`. Useful notes: `priced`, `multiplier off`, `no match`, `no match, substitutes {names}`. Across roughly two thousand rows the picture was: most formulary-3 rows write; formulary 4 and 7 are multiplier-off and can still be written; `no match` is a missing or renamed code, concentrated in a handful of drug names; true write failures were a handful of `priced` rows that still fell back. The multiplier is not a constant 1.45. It varies by unit and price category (bottles often lower than tablets). A set of prices was off by 0.0001. Eligible and eligible2 are independent. He wants that table kept so the gates can be widened from evidence rather than from one claim.

## Procedures and the catalogue

Procedures follow the same rule as drugs: probe, then popup, then fail the claim with `MHC_AddProcedure - Failed to find...`. Do not leave a missed procedure off the claim quietly.

The procedure names he searches, chosen so each returns one row: `INJECTION S/C, IM OR IV (EXCLUDES DRUGS)`, `SURCHARGE - NORMAL, AFTER HOURS`, `SURCHARGE - WEEKEND (SINGAPORE GP ONLY)`, `SURCHARGE - PUBLIC HOLIDAY (SINGAPORE GP ONLY)`.

The old A–Z catalogue scrape is dead. The scrape that works: log into store 1, MHC `01A`, open Add Normal Visit on the latest successful `01A` claim for that store, choose Non-Standard, open the selector. It lists the whole catalogue, 15 per page, and the Next link carries `start=15`, then 30, and so on. Same pattern for procedures (`ClinicIECSelectProcedure.ec`) and diagnoses (`SelectIECDiagnosis.ec`). Page by `start`, do not click Next once per page if the URL can be fetched. He said the click-through was slower than he could click Next himself. `DrugMHC`, `ProcedureMHC`, and `DiagnosisMHC` need `Inactive` and `Last_Seen`. A code not seen on a full walk becomes inactive. The drug table used to be called `McGrindr_MHCItem`.

## Select-patient failures

The old remark `No Selectable Active Scheme` was several different failures crushed into one line. The remark must be `SelectPatient FAIL - {the actual reason}`. He would rather RESET and reattempt the old rows than try to parse that sentence.

Reasons he has actually seen, after the split:

- Member benefit not found / This member benefit not found (`01B` especially).
- Member terminated, or member has been terminated.
- Not eligible for this benefit, or not eligible to visit this clinic.
- Visit date outside cover. Two code paths were producing `(1)` and `(2)`. Keep them distinct in the remark. Do not merge them back into one sentence.
- Patient table empty, or a header row parsed as a patient (`Patient ID Member ID Company Name...`). That is the search returning no data row, or the header being treated as a row.
- Portal text telling him to switch system. Those are the switch-scheme cases above, not failures.
- `no patient match (1 rows)` is a row that was present but rejected by the matcher.

QR visits: for Eagle Services Asia (RTX), the list has two companies for the same patient on the same day. The first is `ESA-DIRECT`. The claim has to go on the `EMPLOYEE` row. If the Employee row is absent, do not click ESA-Direct. Other companies still use the first row.

## Errors he still considered open

These were still failing on a later build. The decimal and rate-limit ones had company. The ones below had not.

- `System has encountered an unexpected error!` on submit, with the submit URL now included in the remark. Seen on `01D` `ClinicEmpVisitAddSubmit.ec` and on `01B` `ClinicIECAvivaEmpVisitAddSubmit.ec`.
- `javascript error: Cannot read properties of null (reading 'getElementsByTagName')` while writing several drugs on one `01K` claim (paracetamol, hexylresorcinol, dextromethorphan, serratiopeptidase). The write script could not see the row.
- Quantity invalid on a drug is a portal rule, not a selector miss.
- `Claim rejected, please try to save again later or select Save (Collect Cash)` is handled by clicking Collect Cash when that button exists.
- `Rate Limit Exceeded` means slow that worker down and retry, not mark the claim dead on the first hit.
- `Conversion from string "" to type 'Decimal'` was an empty price or qty being parsed. Guard the empty string.

Same-day duplicate visit is a portal alert. Look at the current alert handler before inventing a new one. He asked how it is handled. Do not assume it is unhandled.

## What he will do, and what he will not

He will create tables and widen columns. Offer DDL. Do not hide a list in code when it is data he edits. The substitute list moved out of a dictionary for that reason.

He will not let clinic staff edit drug or diagnosis maps. A wrong map is a wrong claim. Mapping UI is his, or it does not exist.

He notices when the artifact he is reading is older than the change you just described. If he says the file does not contain the change, believe him and look again.

He tests by running real claims, then pasting the `mnc` rows, the address bar, and the form action. Ask for those four when a probe misses a whole visit: the probe row (`Note`, `HitCount`, `Path`, `DrugSetId`), the claim-page URL, the popup URL before search, and the popup URL after search.
