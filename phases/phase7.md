PHASE 7: Prescriptions, drug dictionary, and patient files. (Doctor only.)

- Prescription screen: select patient (allergies and chronic diseases displayed prominently at top), Diagnosis, then a grid of items (PrescriptionItems): medicine name with AUTOCOMPLETE from EgyptianMedicines (search both TradeNameEn and TradeNameAr, show ActiveIngredient and Form), Dose, Frequency, Duration, Instructions. Allow free-text medicine if not found.
- ALLERGY ALERT: when adding a medicine, compare its name and ActiveIngredient with the patient's Allergies text; if there is a probable match show a blocking warning dialog and require confirmation. Also log it in AuditLog.
- Save prescription, view patient's prescription history, reprint old ones.
- Print prescription on A5/A4 with clinic header, patient data, Rx items, doctor name, date. RTL-correct.
- Medicines manager: add/edit medicines in the dictionary.
- Patient files: upload (X-ray, lab results: jpg/png/pdf, max 10 MB) stored as VARBINARY(MAX) in PatientFiles; list per patient; view images in a viewer; open PDFs with the default viewer via a temp file; export; delete (Doctor).
Run dotnet build, fix errors, update PROGRESS.md.
