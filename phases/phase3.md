PHASE 3: Login, MainForm shell, and administration. Use the foundation classes listed in PROGRESS.md.

Build:
1. LoginForm: username, password, language toggle (AR/EN), clinic name shown after login. Uses AuthBLL/UserDAL with PBKDF2 verification, lockout after 5 failed attempts, logging to AuditLog.
2. MainForm: side navigation panel + panelContainer (Dock=Fill). Navigation buttons are built from PermissionService so each role sees only its allowed modules. Header shows user name, role, clinic, language toggle, logout. Switching a module loads the UserControl into panelContainer.
3. SuperAdmin screens: ClinicsControl (add/edit/deactivate clinics) and UsersControl (add/edit users, reset password, assign clinic and role, activate/deactivate). Doctors can also manage Receptionist users of their own clinic only.
4. A one-time first-run setup that sets the SuperAdmin password hash (default username admin, ask for a new password on first launch) so the seed user from Phase 1 becomes usable.
5. Placeholder UserControls for the remaining modules so navigation works already.
Run dotnet build, fix errors, update PROGRESS.md.
