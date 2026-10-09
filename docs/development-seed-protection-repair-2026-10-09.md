# Development seed protection repair

## Confirmed cause

The original `Database/003_DevelopmentSeed.sql` inserted literal UTF-8 `TEST-*` bytes into employee columns named `encrypted_*`. These were sample placeholders, not Data Protection ciphertext. Checking Sensitive correctly authorized reveal, but Unprotect could not decrypt these bytes.

Read-only diagnostics on HRMS confirmed all six main protected fields for seed employee 1 matched those exact raw placeholders. This case was not a missing-key problem. The earlier general unavailable-value warning could not distinguish this from an unavailable encryption key.

## Repair

`DevelopmentProtectedDataRepair` matches only the exact original seed row IDs, employee IDs and field bytes. In Development it encrypts those original sample values with the existing `HRMS.PersonalData.v1` service and shared key ring. It does not invent real statutory numbers or bank accounts. The original sample text remains the value that an authorized reveal displays.

- Original personal/bank/statutory seed rows: IDs 1–9 with matching employee IDs.
- Original dependant seed rows: IDs 1–5 with explicitly matching employee IDs.
- A matching seed `BLIND-*` identity index is upgraded to the normal HMAC blind index. Unknown indexes are preserved.
- Only fields matching exact seed bytes are replaced. Existing ciphertext, unknown invalid bytes, different owners, missing fields and retired rows are untouched.
- Conversion is verified before saving and committed in one retry-compatible serializable transaction. Failure commits no partial repair. Exact matching makes reruns idempotent.
- Audit entries record entity IDs, section and field counts only. They never include the values, ciphertext or keys.
- A non-blocking hosted initializer runs this bounded maintenance only in Development. Production is a no-op. No schema or permission changes are made.
- The bank/statutory badge now says **Encrypted at rest**: stored data remains encrypted while authorized users can see a decrypted display.

HRMS repair completed for **59** exact employee seed fields. Read-only post-repair verification for seed employee 1: six expected seed values decrypt, zero raw placeholders, zero unavailable values. The browser verified all seven visible fields (including a dependant) revealed successfully and were masked again with Hide. Existing keys and previously working records are preserved.

## Verification and use

- Application build/start succeeded; existing unrelated warnings remain.
- 46 tests passed, including exact-seed repair, Production no-op, idempotence, genuine ciphertext preservation, unknown bytes preservation, owner/ID safeguards, blind-index compatibility and no values in audit metadata.
- Authorized browser reveal, Hide and reload behavior checked on Alice's employee details.
- Read-only aggregate diagnostic: `dotnet run --project Tools/RecruitmentCheck -- /Users/lameehao/HQHRMS --seed-protection-report`.

Restart `dotnet watch run`, open employee details, then click **Show sensitive details**. Alice's seed values now display as `TEST-*` examples. They are not real EPF/SOCSO/EIS/tax/bank numbers.

Genuine ciphertext with an unavailable original key still cannot be recovered through permission changes or this repair. No plaintext fallback was added to decryption. Production deployments do not run this development-only maintenance; any historical-data recovery there needs a separately approved process.

Local changes on `Main_New_UI`; not committed or pushed.
