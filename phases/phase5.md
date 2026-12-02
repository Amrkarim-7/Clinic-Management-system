PHASE 5: Appointments module.

- Schedule appointment: pick patient (search box), doctor, date/time, VisitType (New/FollowUp), ExamType, notes. Prevent double-booking the same doctor at the same time.
- Statuses: Booked, CheckedIn, Completed, Cancelled, NoShow, with buttons to change status.
- Daily queue view: today's appointments in order, with a "Check-in" button that marks the patient arrived and can open the invoice dialog directly (Phase 6 will connect it).
- Filter by date, doctor, status. Color-coded rows by status.
- Receptionist and Doctor can use it. Full DAL/BLL/UI code, localized.
Run dotnet build, fix errors, update PROGRESS.md.
