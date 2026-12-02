PHASE 4: Patients module (PatientsControl + PatientForm dialog + PatientDAL + PatientBLL).

- DataGridView bound to SQL with localized headers, paging (50 rows/page) for performance.
- Search by name or phone (debounced as-you-type, parameterized LIKE).
- Add/Edit patient: FullName, DateOfBirth (age shown automatically), Gender, Phone, Address, Height, Weight (BMI calculated and shown), ChronicDiseases, Allergies (clearly highlighted with a red warning label when not empty), Notes.
- Validation (required fields, Egyptian phone format 01xxxxxxxxx, realistic height/weight ranges), duplicate phone warning.
- Soft delete (IsDeleted) - Doctor only. Audit log on add/edit/delete.
- Patient "profile" view: basic info, visit history, prescriptions history, files, invoices (read-only summaries; Receptionist doesn't see prescription details).
- Everything async, localized, RTL-aware.
Run dotnet build, fix errors, update PROGRESS.md.
