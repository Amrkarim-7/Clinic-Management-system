using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Dictionary-based localization engine (Arabic RTL / English LTR).
    ///
    /// Usage in UI code:
    ///     label.Text = L.T("patients.title");
    ///     L.SetLanguage("en");            // switches the whole UI at runtime
    ///
    /// Every UI text of the application must come from this dictionary.
    /// Both languages are built from the same table, so a key can never exist in
    /// one language only.
    /// </summary>
    public static class Localization
    {
        public const string Arabic = "ar";
        public const string English = "en";

        /// <summary>Raised after the language changed (all open controls refresh themselves).</summary>
        public static event EventHandler? LanguageChanged;

        /// <summary>Raised after the personal 12h / 24h time format changed.</summary>
        public static event EventHandler? TimeFormatChanged;

        /// <summary>12-hour clock (AM / PM, ص / م in Arabic). The default.</summary>
        public const string TwelveHourFormat = "12h";

        /// <summary>24-hour clock (00:00 - 23:59).</summary>
        public const string TwentyFourHourFormat = "24h";

        /// <summary>Date pattern used by every screen and printout.</summary>
        public const string DatePattern = "dd/MM/yyyy";

        private static string _timeFormat = TwelveHourFormat;

        private static readonly Dictionary<string, string> EnglishStrings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> ArabicStrings =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static readonly HashSet<string> MissingKeysLogged =
            new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private static string _language = Arabic;

        /// <summary>Current language code: "ar" or "en".</summary>
        public static string CurrentLanguage => _language;

        /// <summary>Current personal clock format: "12h" or "24h".</summary>
        public static string CurrentTimeFormat => _timeFormat;

        /// <summary>True when the 24-hour clock is selected.</summary>
        public static bool Uses24HourTime =>
            string.Equals(_timeFormat, TwentyFourHourFormat, StringComparison.OrdinalIgnoreCase);

        /// <summary>Time pattern derived from the personal preference.</summary>
        public static string TimePattern => Uses24HourTime ? "HH:mm" : "hh:mm tt";

        /// <summary>Date + time pattern derived from the personal preference.</summary>
        public static string DateTimePattern => DatePattern + " " + TimePattern;


        /// <summary>True when the UI must be right-to-left (Arabic).</summary>
        public static bool IsRightToLeft => string.Equals(_language, Arabic, StringComparison.OrdinalIgnoreCase);

        /// <summary>Culture used only for formatting dates / numbers (never for parsing user input).</summary>
        public static CultureInfo FormatCulture =>
            IsRightToLeft ? CultureInfo.GetCultureInfo("ar-EG") : CultureInfo.GetCultureInfo("en-US");

        /// <summary>All known localization keys.</summary>
        public static IEnumerable<string> Keys => EnglishStrings.Keys;

        /// <summary>Number of keys (used by the verification tooling / progress log).</summary>
        public static int KeyCount => EnglishStrings.Count;

        /// <summary>Read-only English dictionary (diagnostics).</summary>
        public static IReadOnlyDictionary<string, string> EnglishDictionary => EnglishStrings;

        /// <summary>Read-only Arabic dictionary (diagnostics).</summary>
        public static IReadOnlyDictionary<string, string> ArabicDictionary => ArabicStrings;

        static Localization()
        {
            foreach ((string key, string english, string arabic) in Seed)
            {
                EnglishStrings[key] = english;
                ArabicStrings[key] = arabic;
            }
        }

        /// <summary>
        /// Applies the language without saving it to appsettings.json.
        /// Raises <see cref="LanguageChanged"/> and re-applies RTL to every open form.
        /// </summary>
        public static void SetLanguage(string? language)
        {
            string normalized = NormalizeLanguage(language);
            bool changed = !string.Equals(_language, normalized, StringComparison.OrdinalIgnoreCase);
            _language = normalized;

            RefreshOpenForms();

            try
            {
                LanguageChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Logger.Error("A LanguageChanged subscriber failed.", ex);
            }

            if (changed)
                Logger.Info("UI language changed to '" + normalized + "'.");
        }

        /// <summary>
        /// Applies the language AND persists it in appsettings.json.
        /// </summary>
        public static void SetLanguageAndSave(string? language)
        {
            string normalized = NormalizeLanguage(language);
            SetLanguage(normalized);
            AppConfig.SetLanguage(normalized);
        }

        /// <summary>
        /// Applies the personal 12h / 24h clock format and raises
        /// <see cref="TimeFormatChanged"/> so every open screen / preview refreshes.
        /// </summary>
        public static void SetTimeFormat(string? timeFormat)
        {
            string normalized = NormalizeTimeFormat(timeFormat);
            bool changed = !string.Equals(_timeFormat, normalized, StringComparison.OrdinalIgnoreCase);
            _timeFormat = normalized;

            try
            {
                TimeFormatChanged?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Logger.Error("A TimeFormatChanged subscriber failed.", ex);
            }

            if (changed)
                Logger.Info("UI time format changed to '" + normalized + "'.");
        }

        /// <summary>Returns "12h" or "24h" (anything else falls back to 12h).</summary>
        public static string NormalizeTimeFormat(string? timeFormat)
        {
            return string.Equals((timeFormat ?? string.Empty).Trim(), TwentyFourHourFormat, StringComparison.OrdinalIgnoreCase)
                ? TwentyFourHourFormat
                : TwelveHourFormat;
        }

        /// <summary>Applies the central date pattern to a date picker.</summary>
        public static void ApplyDatePickerFormat(DateTimePicker? picker)
        {
            if (picker == null) return;

            picker.Format = DateTimePickerFormat.Custom;
            picker.CustomFormat = DatePattern;
        }

        /// <summary>Applies the central date + time pattern to a date-time picker.</summary>
        public static void ApplyDateTimePickerFormat(DateTimePicker? picker)
        {
            if (picker == null) return;

            picker.Format = DateTimePickerFormat.Custom;
            picker.CustomFormat = DateTimePattern;
        }

        /// <summary>Returns "ar" or "en" (anything else falls back to Arabic).</summary>
        public static string NormalizeLanguage(string? language)        {
            if (string.IsNullOrWhiteSpace(language)) return Arabic;
            string value = language.Trim().ToLowerInvariant();
            return value.StartsWith("en", StringComparison.Ordinal) ? English : Arabic;
        }

        /// <summary>Localized text for a key. Unknown keys return the key itself and are logged once.</summary>
        public static string T(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            Dictionary<string, string> dictionary = IsRightToLeft ? ArabicStrings : EnglishStrings;

            if (dictionary.TryGetValue(key, out string? value))
                return value;

            // Fallback to the other language so the UI never shows an empty label.
            Dictionary<string, string> fallback = IsRightToLeft ? EnglishStrings : ArabicStrings;
            if (fallback.TryGetValue(key, out string? fallbackValue))
                return fallbackValue;

            if (MissingKeysLogged.Add(key))
                Logger.Warn("Missing localization key: " + key);

            return key;
        }

        /// <summary>Localized, formatted text: L.T("grid.pageInfo", page, pages).</summary>
        public static string T(string key, params object?[] args)
        {
            string format = T(key);
            if (args == null || args.Length == 0) return format;

            try
            {
                return string.Format(FormatCulture, format, args);
            }
            catch (FormatException ex)
            {
                Logger.Error("Invalid format string for localization key '" + key + "'.", ex);
                return format;
            }
        }

        /// <summary>Looks up a key in a specific language (used by reports / printing).</summary>
        public static string GetString(string key, string language)
        {
            Dictionary<string, string> dictionary =
                string.Equals(NormalizeLanguage(language), Arabic, StringComparison.OrdinalIgnoreCase)
                    ? ArabicStrings
                    : EnglishStrings;

            return dictionary.TryGetValue(key, out string? value) ? value : key;
        }

        public static bool HasKey(string key) => !string.IsNullOrEmpty(key) && EnglishStrings.ContainsKey(key);

        /// <summary>
        /// Recursively applies RightToLeft / RightToLeftLayout to a control tree.
        /// Called on every language switch so no screen has to handle direction itself.
        /// </summary>
        public static void ApplyRtl(Control? control)
        {
            if (control == null) return;
            ApplyRtlRecursive(control, IsRightToLeft);
        }

        private static void ApplyRtlRecursive(Control control, bool rtl)
        {
            try
            {
                control.RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No;

                switch (control)
                {
                    case Form form:
                        form.RightToLeftLayout = rtl;
                        break;
                    case TabControl tabControl:
                        tabControl.RightToLeftLayout = rtl;
                        break;
                    case ListView listView:
                        listView.RightToLeftLayout = rtl;
                        break;
                    case TreeView treeView:
                        treeView.RightToLeftLayout = rtl;
                        break;
                }

                foreach (Control child in control.Controls)
                    ApplyRtlRecursive(child, rtl);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not apply RTL to control '" + control.GetType().Name + "'.", ex);
            }
        }

        /// <summary>Applies the current direction to every open form.</summary>
        public static void RefreshOpenForms()
        {
            try
            {
                foreach (Form form in Application.OpenForms)
                {
                    if (form == null || form.IsDisposed) continue;
                    ApplyRtl(form);
                    form.Refresh();
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Could not refresh open forms after a language change.", ex);
            }
        }

        /// <summary>Localized, culture-aware short date.</summary>
        public static string FormatDate(DateTime value) => value.ToString(DatePattern, FormatCulture);

        /// <summary>
        /// Localized date and time. The clock part follows the personal 12h / 24h
        /// preference, so every screen and printout changes immediately.
        /// </summary>
        public static string FormatDateTime(DateTime value) => value.ToString(DateTimePattern, FormatCulture);

        /// <summary>Localized short time (12h with AM / PM or ص / م, or 24h).</summary>
        public static string FormatTime(DateTime value) => value.ToString(TimePattern, FormatCulture);

        /// <summary>Localized time of a time-of-day value (e.g. an appointment slot).</summary>
        public static string FormatTime(TimeSpan value) => FormatTime(DateTime.Today.Add(value));

        /// <summary>Formats money with the localized currency suffix (EGP).</summary>
        public static string FormatMoney(decimal value) =>
            value.ToString("N2", FormatCulture) + " " + T("common.currency");

        // ------------------------------------------------------------------
        //  Seed table: key, English, Arabic.
        //  Both dictionaries are generated from this single table.
        // ------------------------------------------------------------------
        private static readonly (string Key, string En, string Ar)[] Seed =
        {
            // ---------------- Application / shell ----------------
            ("app.title", "Clinic Management System", "نظام إدارة العيادة"),
            ("app.shortTitle", "Clinic Manager", "مدير العيادة"),
            ("app.version", "Version", "الإصدار"),

            // ---------------- Common buttons / words ----------------
            ("common.ok", "OK", "موافق"),
            ("common.cancel", "Cancel", "إلغاء"),
            ("common.save", "Save", "حفظ"),
            ("common.saveChanges", "Save changes", "حفظ التغييرات"),
            ("common.close", "Close", "إغلاق"),
            ("common.add", "Add", "إضافة"),
            ("common.edit", "Edit", "تعديل"),
            ("common.delete", "Delete", "حذف"),
            ("common.remove", "Remove", "إزالة"),
            ("common.searchPlaceholder", "Search...", "بحث..."),
            ("common.refresh", "Refresh", "تحديث"),
            ("common.print", "Print", "طباعة"),
            ("common.preview", "Preview", "معاينة"),
            ("common.export", "Export", "تصدير"),
            ("common.import", "Import", "استيراد"),
            ("common.exportExcel", "Export to Excel", "تصدير إلى Excel"),
            ("common.back", "Back", "رجوع"),
            ("common.next", "Next", "التالي"),
            ("common.previous", "Previous", "السابق"),
            ("common.first", "First", "الأول"),
            ("common.last", "Last", "الأخير"),
            ("common.page", "Page", "صفحة"),
            ("common.of", "of", "من"),
            ("common.total", "Total", "الإجمالي"),
            ("common.all", "All", "الكل"),
            ("common.none", "None", "لا شيء"),
            ("common.yes", "Yes", "نعم"),
            ("common.no", "No", "لا"),
            ("common.confirm", "Confirm", "تأكيد"),
            ("common.warning", "Warning", "تحذير"),
            ("common.error", "Error", "خطأ"),
            ("common.info", "Information", "معلومة"),
            ("common.success", "Success", "تم بنجاح"),
            ("common.loading", "Loading...", "جارٍ التحميل..."),
            ("common.pleaseWait", "Please wait...", "يرجى الانتظار..."),
            ("common.select", "Select", "اختيار"),
            ("common.clear", "Clear", "مسح"),
            ("common.filter", "Filter", "تصفية"),
            ("common.imageFilter", "Images (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|All files (*.*)|*.*", "الصور (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|كل الملفات (*.*)|*.*"),
            ("common.jpgPngFilter", "JPG / PNG images (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png", "صور JPG / PNG (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png"),
            ("common.from", "From", "من"),
            ("common.to", "To", "إلى"),
            ("common.date", "Date", "التاريخ"),
            ("common.time", "Time", "الوقت"),
            ("common.today", "Today", "اليوم"),
            ("common.status", "Status", "الحالة"),
            ("common.actions", "Actions", "الإجراءات"),
            ("common.details", "Details", "التفاصيل"),
            ("common.notes", "Notes", "ملاحظات"),
            ("common.note", "Note", "ملاحظة"),
            ("common.name", "Name", "الاسم"),
            ("common.phone", "Phone", "الهاتف"),
            ("common.address", "Address", "العنوان"),
            ("common.email", "Email", "البريد الإلكتروني"),
            ("common.active", "Active", "نشط"),
            ("common.inactive", "Inactive", "غير نشط"),
            ("common.enabled", "Enabled", "مُفعّل"),
            ("common.disabled", "Disabled", "مُعطّل"),
            ("common.createdBy", "Created by", "أنشأه"),
            ("common.createdDate", "Created date", "تاريخ الإنشاء"),
            ("common.required", "Required", "مطلوب"),
            ("common.optional", "Optional", "اختياري"),
            ("common.noData", "No data to display.", "لا توجد بيانات لعرضها."),
            ("common.records", "Records", "السجلات"),
            ("common.amount", "Amount", "المبلغ"),
            ("common.description", "Description", "الوصف"),
            ("common.type", "Type", "النوع"),
            ("common.role", "Role", "الصلاحية"),
            ("common.clinic", "Clinic", "العيادة"),
            ("common.user", "User", "المستخدم"),
            ("common.password", "Password", "كلمة المرور"),
            ("common.username", "Username", "اسم المستخدم"),
            ("common.language", "Language", "اللغة"),
            ("common.arabic", "Arabic", "العربية"),
            ("common.english", "English", "English"),
            ("common.minutes", "minutes", "دقيقة"),
            ("common.years", "years", "سنة"),
            ("common.year", "Year", "سنة"),
            ("common.month", "Month", "شهر"),
            ("common.day", "Day", "يوم"),
            ("common.cash", "Cash", "نقدي"),
            ("common.card", "Card", "بطاقة"),
            ("common.wallet", "Wallet", "محفظة إلكترونية"),
            ("common.transfer", "Bank transfer", "تحويل بنكي"),
            ("common.view", "View", "عرض"),
            ("common.open", "Open", "فتح"),
            ("common.download", "Download", "تنزيل"),
            ("common.upload", "Upload", "رفع"),
            ("common.browse", "Browse...", "استعراض..."),
            ("common.apply", "Apply", "تطبيق"),
            ("common.reset", "Reset", "إعادة تعيين"),
            ("common.help", "Help", "مساعدة"),
            ("common.about", "About", "حول"),
            ("common.exit", "Exit", "خروج"),
            ("common.logout", "Logout", "تسجيل الخروج"),
            ("common.login", "Login", "تسجيل الدخول"),
            ("common.welcome", "Welcome", "مرحباً"),
            ("common.count", "Count", "العدد"),
            ("common.code", "Code", "الكود"),
            ("common.id", "ID", "المعرف"),
            ("common.gender", "Gender", "النوع"),
            ("common.male", "Male", "ذكر"),
            ("common.female", "Female", "أنثى"),
            ("common.age", "Age", "العمر"),
            ("common.patient", "Patient", "المريض"),
            ("common.doctor", "Doctor", "الطبيب"),
            ("common.receptionist", "Receptionist", "موظف الاستقبال"),
            ("common.superAdmin", "Super Admin", "مدير النظام"),
            ("common.new", "New", "جديد"),
            ("common.discard", "Discard", "تجاهل"),
            ("common.currency", "EGP", "ج.م"),
            ("common.percent", "%", "%"),

            // ---------------- Navigation ----------------
            ("nav.dashboard", "Dashboard", "لوحة التحكم"),
            ("nav.patients", "Patients", "المرضى"),
            ("nav.appointments", "Appointments", "المواعيد"),
            ("nav.queue", "Daily Queue", "طابور اليوم"),
            ("nav.billing", "Billing", "الفواتير"),
            ("nav.prescriptions", "Prescriptions", "الروشتات"),
            ("nav.patientFiles", "Patient Files", "ملفات المرضى"),
            ("nav.medicines", "Medicines", "دليل الأدوية"),
            ("nav.expenses", "Expenses", "المصروفات"),
            ("nav.reports", "Reports", "التقارير"),
            ("nav.clinics", "Clinics", "العيادات"),
            ("nav.users", "Users", "المستخدمون"),
            ("nav.settings", "Settings", "الإعدادات"),
            ("nav.auditLog", "Audit Log", "سجل التدقيق"),
            ("nav.backup", "Backup & Restore", "النسخ الاحتياطي والاستعادة"),
            ("nav.mainMenu", "Main Menu", "القائمة الرئيسية"),

            // ---------------- Login ----------------
            ("login.title", "Login", "تسجيل الدخول"),
            ("login.subtitle", "Sign in to continue", "سجّل الدخول للمتابعة"),
            ("login.username", "Username", "اسم المستخدم"),
            ("login.password", "Password", "كلمة المرور"),
            ("login.button", "Login", "دخول"),
            ("login.failed", "Invalid username or password.", "اسم المستخدم أو كلمة المرور غير صحيحة."),
            ("login.locked", "Account locked. Try again in {0} minute(s).", "تم قفل الحساب. حاول مرة أخرى بعد {0} دقيقة."),
            ("login.inactive", "This account is disabled. Contact the administrator.", "هذا الحساب معطّل. يرجى التواصل مع مدير النظام."),
            ("login.required", "Please enter username and password.", "يرجى إدخال اسم المستخدم وكلمة المرور."),
            ("login.welcomeBack", "Welcome back, {0}", "مرحباً بعودتك، {0}"),
            ("login.clinic", "Clinic", "العيادة"),
            ("login.attemptsLeft", "Invalid credentials. Attempts left: {0}", "بيانات الدخول غير صحيحة. المحاولات المتبقية: {0}"),
            ("login.firstRunTitle", "First-run setup", "الإعداد الأولي"),
            ("login.firstRunText", "Set a new password for the administrator account (admin).", "قم بتعيين كلمة مرور جديدة لحساب المدير (admin)."),
            ("login.newPassword", "New password", "كلمة المرور الجديدة"),
            ("login.confirmPassword", "Confirm password", "تأكيد كلمة المرور"),
            ("login.passwordMismatch", "Passwords do not match.", "كلمتا المرور غير متطابقتين."),
            ("login.passwordTooShort", "Password must be at least {0} characters.", "يجب أن تكون كلمة المرور {0} أحرف على الأقل."),
            ("login.setupComplete", "Administrator password has been set. You can log in now.", "تم تعيين كلمة مرور المدير. يمكنك تسجيل الدخول الآن."),

            // ---------------- Connection settings ----------------
            ("conn.title", "Connection Settings", "إعدادات الاتصال"),
            ("conn.subtitle", "Configure the SQL Server connection", "قم بضبط الاتصال بخادم SQL Server"),
            ("conn.server", "Server", "الخادم"),
            ("conn.database", "Database", "قاعدة البيانات"),
            ("conn.authentication", "Authentication", "طريقة المصادقة"),
            ("conn.windowsAuth", "Windows Authentication", "مصادقة Windows"),
            ("conn.sqlAuth", "SQL Server Authentication", "مصادقة SQL Server"),
            ("conn.username", "Username", "اسم المستخدم"),
            ("conn.password", "Password", "كلمة المرور"),
            ("conn.encrypt", "Encrypt connection", "تشفير الاتصال"),
            ("conn.trustCert", "Trust server certificate", "الوثوق بشهادة الخادم"),
            ("conn.timeout", "Timeout (seconds)", "مهلة الاتصال (ثانية)"),
            ("conn.test", "Test Connection", "اختبار الاتصال"),
            ("conn.testing", "Testing...", "جارٍ الاختبار..."),
            ("conn.testSuccess", "Connection successful.", "تم الاتصال بنجاح."),
            ("conn.testFailed", "Connection failed: {0}", "فشل الاتصال: {0}"),
            ("conn.saved", "Connection settings saved.", "تم حفظ إعدادات الاتصال."),
            ("conn.required", "Server and database are required.", "الخادم واسم قاعدة البيانات مطلوبان."),
            ("conn.hint", "Example: . or .\\SQLEXPRESS or SERVERNAME", "مثال: . أو .\\SQLEXPRESS أو اسم الخادم"),
            ("conn.titleFirstRun", "First run — Database connection", "التشغيل الأول — الاتصال بقاعدة البيانات"),
            ("conn.cannotContinue", "The application cannot start without a database connection.", "لا يمكن تشغيل التطبيق بدون الاتصال بقاعدة البيانات."),
            ("conn.sqlPasswordNote", "The SQL password is stored in appsettings.json as plain text. Windows Authentication is recommended.", "تُحفظ كلمة مرور SQL في ملف appsettings.json كنص عادي. يُفضّل استخدام مصادقة Windows."),

            // ---------------- Main shell ----------------
            ("main.title", "Clinic Management System", "نظام إدارة العيادة"),
            ("main.header", "Clinic Management System", "نظام إدارة العيادة"),
            ("main.logoutConfirm", "Do you want to log out?", "هل تريد تسجيل الخروج؟"),
            ("main.logoutTitle", "Logout", "تسجيل الخروج"),
            ("main.language", "Language", "اللغة"),
            ("main.switchToArabic", "العربية", "العربية"),
            ("main.switchToEnglish", "English", "English"),
            ("main.noPermission", "You do not have permission to access this module.", "ليس لديك صلاحية للوصول إلى هذا القسم."),
            ("main.moduleUnavailable", "This module is not available yet.", "هذا القسم غير متاح بعد."),
            ("main.sessionExpired", "Your session has expired. Please log in again.", "انتهت الجلسة. يرجى تسجيل الدخول مرة أخرى."),
            ("main.menu", "Menu", "القائمة"),
            ("main.welcomeUser", "Welcome, {0}", "مرحباً، {0}"),
            ("main.role", "Role", "الصلاحية"),
            ("main.placeholderTitle", "Welcome to the Clinic Management System", "مرحباً بك في نظام إدارة العيادة"),
            ("main.placeholderText", "Use the navigation menu to start working.", "استخدم قائمة التنقل لبدء العمل."),

            // ---------------- Dashboard ----------------
            ("dashboard.title", "Dashboard", "لوحة التحكم"),
            ("dashboard.todayPatients", "Today's Patients", "مرضى اليوم"),
            ("dashboard.todayRevenue", "Today's Revenue", "إيرادات اليوم"),
            ("dashboard.pendingAppointments", "Pending Appointments", "مواعيد معلّقة"),
            ("dashboard.todayInvoices", "Today's Invoices", "فواتير اليوم"),
            ("dashboard.outstanding", "Outstanding Balance", "المبالغ المستحقة"),
            ("dashboard.monthlyNet", "This Month's Net Income", "صافي دخل الشهر"),
            ("dashboard.quickActions", "Quick Actions", "إجراءات سريعة"),
            ("dashboard.autoRefresh", "Auto refresh (60 s)", "تحديث تلقائي (٦٠ ثانية)"),
            ("dashboard.lastUpdated", "Last updated: {0}", "آخر تحديث: {0}"),
            ("dashboard.refreshNow", "Refresh now", "تحديث الآن"),
            ("dashboard.noClinic", "Please select a clinic to see the dashboard.", "اختر عيادة لعرض لوحة التحكم."),
            ("dashboard.financialHidden", "Financial figures are only shown to doctors.", "الأرقام المالية تظهر للأطباء فقط."),

            // ---------------- Patients ----------------
            ("patients.title", "Patients", "المرضى"),
            ("patients.add", "Add Patient", "إضافة مريض"),
            ("patients.edit", "Edit Patient", "تعديل بيانات المريض"),
            ("patients.delete", "Delete Patient", "حذف المريض"),
            ("patients.searchPlaceholder", "Search by name, phone or file number...", "ابحث بالاسم أو رقم الهاتف أو رقم الملف..."),
            ("patients.fullName", "Full Name", "الاسم بالكامل"),
            ("patients.dateOfBirth", "Date of Birth", "تاريخ الميلاد"),
            ("patients.gender", "Gender", "النوع"),
            ("patients.phone", "Phone", "الهاتف"),
            ("patients.address", "Address", "العنوان"),
            ("patients.height", "Height (cm)", "الطول (سم)"),
            ("patients.weight", "Weight (kg)", "الوزن (كجم)"),
            ("patients.bmi", "BMI", "مؤشر كتلة الجسم"),
            ("patients.chronicDiseases", "Chronic Diseases", "الأمراض المزمنة"),
            ("patients.allergies", "Allergies", "الحساسية"),
            ("patients.notes", "Notes", "ملاحظات"),
            ("patients.age", "Age", "العمر"),
            ("patients.createdDate", "Registered On", "تاريخ التسجيل"),
            ("patients.deleteConfirm", "Delete this patient? The record is kept but hidden (soft delete).", "هل تريد حذف هذا المريض؟ سيتم إخفاء السجل مع الاحتفاظ به (حذف منطقي)."),
            ("patients.deleteTitle", "Delete Patient", "حذف المريض"),
            ("patients.saved", "Patient saved successfully.", "تم حفظ بيانات المريض بنجاح."),
            ("patients.saveFailed", "Could not save the patient.", "تعذّر حفظ بيانات المريض."),
            ("patients.deleted", "Patient deleted.", "تم حذف المريض."),
            ("patients.validation.nameRequired", "Full name is required.", "الاسم بالكامل مطلوب."),
            ("patients.validation.dobRequired", "Date of birth is required.", "تاريخ الميلاد مطلوب."),
            ("patients.validation.phoneInvalid", "Phone must be 11 digits starting with 01 (e.g. 01012345678).", "رقم الهاتف يجب أن يكون 11 رقماً ويبدأ بـ 01 (مثال: 01012345678)."),
            ("patients.validation.heightRange", "Height must be between 30 and 250 cm.", "يجب أن يكون الطول بين 30 و250 سم."),
            ("patients.validation.weightRange", "Weight must be between 1 and 300 kg.", "يجب أن يكون الوزن بين 1 و300 كجم."),
            ("patients.validation.duplicatePhone", "A patient with this phone already exists: {0}", "يوجد مريض آخر بنفس رقم الهاتف: {0}"),
            ("patients.profile", "Patient Profile", "ملف المريض"),
            ("patients.history", "Visit History", "سجل الزيارات"),
            ("patients.allergyAlert", "ALLERGY WARNING", "تنبيه حساسية"),
            ("patients.chronicAlert", "Chronic diseases", "أمراض مزمنة"),
            ("patients.noPatients", "No patients found.", "لا يوجد مرضى."),
            ("patients.selectPatient", "Select a patient", "اختر مريضاً"),
            ("patients.invoices", "Invoices", "الفواتير"),
            ("patients.files", "Files", "الملفات"),
            ("patients.visits", "Visits", "الزيارات"),
            ("patients.fileNumber", "File No.", "رقم الملف"),

            // ---------------- Appointments ----------------
            ("appointments.title", "Appointments", "المواعيد"),
            ("appointments.add", "New Appointment", "موعد جديد"),
            ("appointments.edit", "Edit Appointment", "تعديل الموعد"),
            ("appointments.patient", "Patient", "المريض"),
            ("appointments.doctor", "Doctor", "الطبيب"),
            ("appointments.dateTime", "Date & Time", "التاريخ والوقت"),
            ("appointments.visitType", "Visit Type", "نوع الزيارة"),
            ("appointments.examType", "Examination Type", "نوع الفحص"),
            ("appointments.status", "Status", "الحالة"),
            ("appointments.notes", "Notes", "ملاحظات"),
            ("appointments.new", "New", "جديد"),
            ("appointments.followUp", "Follow-up", "متابعة"),
            ("appointments.status.booked", "Booked", "محجوز"),
            ("appointments.status.checkedIn", "Checked In", "حضر"),
            ("appointments.status.completed", "Completed", "مكتمل"),
            ("appointments.status.cancelled", "Cancelled", "ملغي"),
            ("appointments.status.noShow", "No Show", "لم يحضر"),
            ("appointments.status.pendingConfirmation", "Pending Confirmation", "بانتظار التأكيد"),
            ("source.internal", "Internal", "داخلي"),
            ("source.web", "Web", "الموقع الإلكتروني"),
            ("appointments.checkIn", "Check In", "تسجيل الحضور"),
            ("appointments.markCompleted", "Complete", "إنهاء الزيارة"),
            ("appointments.markNoShow", "No Show", "لم يحضر"),
            ("appointments.cancel", "Cancel Appointment", "إلغاء الموعد"),
            ("appointments.duplicateSlot", "This doctor already has an appointment at this time.", "يوجد موعد آخر لنفس الطبيب في هذا التوقيت."),
            ("appointments.filterDate", "Date", "التاريخ"),
            ("appointments.filterDoctor", "Doctor", "الطبيب"),
            ("appointments.filterStatus", "Status", "الحالة"),
            ("appointments.todayQueue", "Today's Queue", "طابور اليوم"),
            ("appointments.saved", "Appointment saved.", "تم حفظ الموعد."),
            ("appointments.cancelled", "Appointment cancelled.", "تم إلغاء الموعد."),
            ("appointments.validation.patientRequired", "Please select a patient.", "يرجى اختيار المريض."),
            ("appointments.validation.doctorRequired", "Please select a doctor.", "يرجى اختيار الطبيب."),
            ("appointments.validation.dateRequired", "Please choose a date and time.", "يرجى تحديد التاريخ والوقت."),
            ("appointments.noAppointments", "No appointments found.", "لا توجد مواعيد."),
            ("appointments.cancelConfirm", "Cancel this appointment?", "هل تريد إلغاء هذا الموعد؟"),

            // ---------------- Daily queue ----------------
            ("queue.title", "Daily Queue", "طابور اليوم"),
            ("queue.number", "Queue No.", "رقم الدور"),
            ("queue.waiting", "Waiting", "في الانتظار"),
            ("queue.withDoctor", "With Doctor", "مع الطبيب"),
            ("queue.done", "Done", "انتهى"),
            ("queue.callNext", "Call Next", "استدعاء التالي"),
            ("queue.empty", "The queue is empty.", "الطابور فارغ."),
            ("queue.checkIn", "Check In", "تسجيل الحضور"),
            ("queue.paymentStatus", "Payment Status", "حالة الدفع"),
            ("queue.noInvoice", "No invoice", "بدون فاتورة"),

            // ---------------- Billing ----------------
            ("billing.title", "Billing", "الفواتير"),
            ("billing.invoice", "Invoice", "فاتورة"),
            ("billing.invoiceNumber", "Invoice No.", "رقم الفاتورة"),
            ("billing.queueNumber", "Queue No.", "رقم الدور"),
            ("billing.examFee", "Examination Fee", "قيمة الكشف"),
            ("billing.discount", "Discount", "الخصم"),
            ("billing.amountPaid", "Amount Paid", "المبلغ المدفوع"),
            ("billing.remaining", "Remaining", "المتبقي"),
            ("billing.total", "Total", "الإجمالي"),
            ("billing.paymentStatus", "Payment Status", "حالة الدفع"),
            ("billing.paymentMethod", "Payment Method", "طريقة الدفع"),
            ("billing.status.paid", "Paid", "مدفوع"),
            ("billing.status.partial", "Partial", "مدفوع جزئياً"),
            ("billing.status.unpaid", "Unpaid", "غير مدفوع"),
            ("billing.status.cancelled", "Cancelled", "ملغاة"),
            ("billing.createInvoice", "Create Invoice", "إنشاء فاتورة"),
            ("billing.payRemaining", "Pay Remaining", "سداد المتبقي"),
            ("billing.cancelInvoice", "Cancel Invoice", "إلغاء الفاتورة"),
            ("billing.cancelReason", "Cancellation Reason", "سبب الإلغاء"),
            ("billing.cancelConfirm", "Cancel this invoice? It will be kept in the records.", "هل تريد إلغاء هذه الفاتورة؟ سيتم الاحتفاظ بها في السجلات."),
            ("billing.receipt", "Receipt", "إيصال"),
            ("billing.printA4", "Print A4 Invoice", "طباعة فاتورة A4"),
            ("billing.printThermal", "Print 80mm Receipt", "طباعة إيصال 80 مم"),
            ("billing.saved", "Invoice created. Queue number: {0}", "تم إنشاء الفاتورة. رقم الدور: {0}"),
            ("billing.validation.feeRequired", "Examination fee is required.", "قيمة الكشف مطلوبة."),
            ("billing.validation.discountTooLarge", "Discount cannot exceed the examination fee.", "لا يمكن أن يتجاوز الخصم قيمة الكشف."),
            ("billing.validation.amountTooLarge", "Paid amount cannot exceed the total.", "لا يمكن أن يتجاوز المبلغ المدفوع الإجمالي."),
            ("billing.patientName", "Patient Name", "اسم المريض"),
            ("billing.invoiceDate", "Invoice Date", "تاريخ الفاتورة"),
            ("billing.noInvoices", "No invoices found.", "لا توجد فواتير."),
            ("billing.paidAmount", "Paid", "المدفوع"),
            ("billing.extraPayment", "Additional Payment", "دفعة إضافية"),
            ("billing.paymentSaved", "Payment recorded.", "تم تسجيل الدفعة."),
            ("billing.cancelled", "Invoice cancelled.", "تم إلغاء الفاتورة."),
            ("billing.selectPatient", "Select a patient first.", "يرجى اختيار المريض أولاً."),
            ("billing.invoiceTitle", "Invoice", "فاتورة"),
            ("billing.thankYou", "Thank you for visiting.", "شكراً لزيارتكم."),
            ("billing.filterAllStatuses", "All payment statuses", "كل حالات الدفع"),
            ("billing.filterAllMethods", "All payment methods", "كل طرق الدفع"),
            ("billing.searchPlaceholder", "Search by patient name, phone or file number...", "ابحث باسم المريض أو رقم الهاتف أو رقم الملف..."),
            ("billing.pageSizeHint", "50 invoices per page", "50 فاتورة في الصفحة"),
            ("billing.reasonTooShort", "Please enter a cancellation reason of at least {0} characters.", "يرجى إدخال سبب إلغاء من {0} أحرف على الأقل."),
            ("billing.cancelTodayOnly", "A receptionist can cancel only invoices created today.", "يمكن لموظف الاستقبال إلغاء فواتير اليوم فقط."),
            ("billing.cancelConfirmDetails", "Cancel invoice #{0} for {1}?\nAmount: {2}\nReason: {3}\n\nThe invoice is kept in the records and the cancellation is written to the audit log.", "هل تريد إلغاء الفاتورة رقم {0} للعميل {1}؟\nالمبلغ: {2}\nالسبب: {3}\n\nسيتم الاحتفاظ بالفاتورة في السجلات وسيُسجل الإلغاء في سجل المراجعة."),
            ("billing.cancelDialogTitle", "Confirm cancellation", "تأكيد الإلغاء"),
            ("billing.cancelledBy", "Cancelled by", "ألغاها"),
            ("billing.cancelledDate", "Cancellation date", "تاريخ الإلغاء"),
            ("billing.dateFilterHint", "Clear a date checkbox to remove that limit.", "أزل تحديد مربع التاريخ لإلغاء هذا الحد."),
            ("billing.noClinic", "This account is not attached to a clinic, so invoices cannot be shown. Sign in as a clinic user.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن عرض الفواتير. سجّل الدخول بمستخدم تابع لعيادة."),
            ("billing.queueDate", "Queue Date", "تاريخ الدور"),
            ("billing.amountToPay", "Amount to pay", "المبلغ المطلوب دفعه"),
            ("billing.payTitle", "Pay Remaining Balance", "سداد المتبقي"),
            ("billing.reasonRequired", "A cancellation reason is required.", "يجب إدخال سبب الإلغاء."),
            ("billing.cancelHint", "The invoice stays in the records and is marked as cancelled.", "تبقى الفاتورة محفوظة في السجلات وتظهر بحالة ملغاة."),
            ("billing.alreadyCancelled", "This invoice is already cancelled.", "هذه الفاتورة ملغاة بالفعل."),
            ("billing.alreadyPaid", "This invoice has no remaining balance.", "لا يوجد مبلغ متبقٍ على هذه الفاتورة."),
            ("billing.cannotPayCancelled", "A cancelled invoice cannot receive a payment.", "لا يمكن تسجيل دفعة لفاتورة ملغاة."),
            ("billing.paymentFailed", "The payment could not be recorded. The invoice may have changed; refresh the list and try again.", "تعذّر تسجيل الدفعة. قد تكون الفاتورة تغيّرت، حدّث القائمة وحاول مرة أخرى."),
            ("billing.validation.patientRequired", "Please select a patient.", "يرجى اختيار المريض."),
            ("billing.validation.amountRequired", "Please enter an amount greater than zero.", "يرجى إدخال مبلغ أكبر من صفر."),
            ("billing.validation.amountExceedsRemaining", "The payment cannot exceed the remaining amount ({0}).", "لا يمكن أن يتجاوز المبلغ المدفوع المتبقي ({0})."),
            ("billing.validation.feeTooLarge", "The examination fee cannot exceed {0}.", "لا يمكن أن تتجاوز قيمة الكشف {0}."),
            ("billing.validation.invalidMethod", "Unknown payment method.", "طريقة الدفع غير معروفة."),
            ("billing.validation.invalidStatus", "Unknown payment status.", "حالة الدفع غير معروفة."),
            ("billing.invoiceExistsForAppointment", "An invoice already exists for this appointment: invoice {0}, queue number {1}.", "توجد فاتورة بالفعل لهذا الموعد: فاتورة {0} برقم دور {1}."),
            ("billing.printNow", "Print the invoice now?", "هل تريد طباعة الفاتورة الآن؟"),
            ("billing.appointmentHint", "Linked appointment: {0}", "الموعد المرتبط: {0}"),
            ("billing.printedOn", "Printed on {0}", "تمت الطباعة في {0}"),
            ("billing.dateFrom", "From date", "من تاريخ"),
            ("billing.dateTo", "To date", "إلى تاريخ"),

            // ---------------- Prescriptions ----------------
            ("prescriptions.title", "Prescriptions", "الروشتات"),
            ("prescriptions.new", "New Prescription", "روشتة جديدة"),
            ("prescriptions.diagnosis", "Diagnosis", "التشخيص"),
            ("prescriptions.notes", "Notes", "ملاحظات"),
            ("prescriptions.items", "Medicines", "الأدوية"),
            ("prescriptions.medicine", "Medicine", "الدواء"),
            ("prescriptions.dose", "Dose", "الجرعة"),
            ("prescriptions.frequency", "Frequency", "عدد المرات"),
            ("prescriptions.duration", "Duration", "المدة"),
            ("prescriptions.instructions", "Instructions", "التعليمات"),
            ("prescriptions.addItem", "Add Medicine", "إضافة دواء"),
            ("prescriptions.removeItem", "Remove", "إزالة"),
            ("prescriptions.save", "Save Prescription", "حفظ الروشتة"),
            ("prescriptions.print", "Print Prescription", "طباعة الروشتة"),
            ("prescriptions.history", "Prescription History", "سجل الروشتات"),
            ("prescriptions.date", "Date", "التاريخ"),
            ("prescriptions.doctorName", "Doctor", "الطبيب"),
            ("prescriptions.rx", "Rx", "الروشتة"),
            ("prescriptions.noItems", "Add at least one medicine.", "أضف دواءً واحداً على الأقل."),
            ("prescriptions.validation.medicineRequired", "Medicine name is required.", "اسم الدواء مطلوب."),
            ("prescriptions.validation.itemRequired", "The prescription must contain at least one medicine.", "يجب أن تحتوي الروشتة على دواء واحد على الأقل."),
            ("prescriptions.allergyWarningTitle", "Allergy Warning", "تنبيه حساسية"),
            ("prescriptions.allergyWarning", "The patient is allergic to: {0}\nMedicine: {1}\nDo you still want to add it?", "المريض لديه حساسية من: {0}\nالدواء: {1}\nهل تريد إضافته على أي حال؟"),
            ("prescriptions.saved", "Prescription saved.", "تم حفظ الروشتة."),
            ("prescriptions.medicineSearch", "Search medicine by name...", "ابحث عن الدواء بالاسم..."),
            ("prescriptions.activeIngredient", "Active Ingredient", "المادة الفعالة"),
            ("prescriptions.form", "Form", "الشكل الدوائي"),
            ("prescriptions.strength", "Strength", "التركيز"),
            ("prescriptions.freeText", "Use free text", "استخدام نص حر"),
            ("prescriptions.noPrescriptions", "No prescriptions found.", "لا توجد روشتات."),
            ("prescriptions.selectPatient", "Select a patient first.", "يرجى اختيار المريض أولاً."),

            // ---------------- Medicines ----------------
            ("medicines.title", "Medicine Dictionary", "دليل الأدوية"),
            ("medicines.tradeNameEn", "Trade Name (English)", "الاسم التجاري (إنجليزي)"),
            ("medicines.tradeNameAr", "Trade Name (Arabic)", "الاسم التجاري (عربي)"),
            ("medicines.activeIngredient", "Active Ingredient", "المادة الفعالة"),
            ("medicines.form", "Form", "الشكل الدوائي"),
            ("medicines.strength", "Strength", "التركيز"),
            ("medicines.add", "Add Medicine", "إضافة دواء"),
            ("medicines.edit", "Edit Medicine", "تعديل الدواء"),
            ("medicines.delete", "Delete Medicine", "حذف الدواء"),
            ("medicines.saved", "Medicine saved.", "تم حفظ الدواء."),
            ("medicines.deleted", "Medicine deleted.", "تم حذف الدواء."),
            ("medicines.validation.nameRequired", "Trade name is required.", "الاسم التجاري مطلوب."),
            ("medicines.searchPlaceholder", "Search by name or ingredient...", "ابحث بالاسم أو المادة الفعالة..."),
            ("medicines.deleteConfirm", "Delete this medicine?", "هل تريد حذف هذا الدواء؟"),
            ("medicines.noMedicines", "No medicines found.", "لا توجد أدوية."),

            // ---------------- Patient files ----------------
            ("files.title", "Patient Files", "ملفات المرضى"),
            ("files.upload", "Upload File", "رفع ملف"),
            ("files.download", "Download", "تنزيل"),
            ("files.open", "Open", "فتح"),
            ("files.delete", "Delete", "حذف"),
            ("files.fileName", "File Name", "اسم الملف"),
            ("files.fileType", "File Type", "نوع الملف"),
            ("files.description", "Description", "الوصف"),
            ("files.uploadDate", "Upload Date", "تاريخ الرفع"),
            ("files.uploadedBy", "Uploaded By", "رفعه"),
            ("files.view", "View", "عرض"),
            ("files.maxSize", "Maximum file size is 10 MB.", "الحد الأقصى لحجم الملف 10 ميجابايت."),
            ("files.invalidType", "Only JPG, PNG and PDF files are allowed.", "يُسمح فقط بملفات JPG وPNG وPDF."),
            ("files.deleteConfirm", "Delete this file permanently?", "هل تريد حذف هذا الملف نهائياً؟"),
            ("files.saved", "File uploaded.", "تم رفع الملف."),
            ("files.noFiles", "No files for this patient.", "لا توجد ملفات لهذا المريض."),
            ("files.deleted", "File deleted.", "تم حذف الملف."),

            // ---------------- Expenses ----------------
            ("expenses.title", "Expenses", "المصروفات"),
            ("expenses.add", "Add Expense", "إضافة مصروف"),
            ("expenses.edit", "Edit Expense", "تعديل المصروف"),
            ("expenses.delete", "Delete Expense", "حذف المصروف"),
            ("expenses.itemName", "Item", "البند"),
            ("expenses.date", "Date", "التاريخ"),
            ("expenses.amount", "Amount", "المبلغ"),
            ("expenses.description", "Description", "الوصف"),
            ("expenses.total", "Total Expenses", "إجمالي المصروفات"),
            ("expenses.deleteConfirm", "Delete this expense?", "هل تريد حذف هذا المصروف؟"),
            ("expenses.saved", "Expense saved.", "تم حفظ المصروف."),
            ("expenses.deleted", "Expense deleted.", "تم حذف المصروف."),
            ("expenses.validation.itemRequired", "Item name is required.", "اسم البند مطلوب."),
            ("expenses.validation.amountPositive", "Amount must be greater than zero.", "يجب أن يكون المبلغ أكبر من صفر."),
            ("expenses.noExpenses", "No expenses found.", "لا توجد مصروفات."),
            ("expenses.noClinic", "This account is not attached to a clinic, so it has no expenses. Sign in with a clinic account.", "هذا الحساب غير مرتبط بعيادة، لذلك لا توجد له مصروفات. سجّل الدخول بحساب عيادة."),
            ("expenses.pageSizeHint", "50 expenses per page", "50 مصروفاً في الصفحة"),
            ("expenses.searchPlaceholder", "Search by item name...", "ابحث باسم البند..."),
            ("expenses.dateFrom", "From date", "من تاريخ"),
            ("expenses.dateTo", "To date", "إلى تاريخ"),
            ("expenses.thisMonth", "This month", "هذا الشهر"),
            ("expenses.allDates", "All dates", "كل التواريخ"),
            ("expenses.totalForRange", "Total of the selected period: {0}", "إجمالي الفترة المحددة: {0}"),
            ("expenses.itemPlaceholder", "e.g. Electricity bill", "مثال: فاتورة الكهرباء"),
            ("expenses.descriptionPlaceholder", "Optional details...", "تفاصيل اختيارية..."),
            ("expenses.formHint", "The expense date cannot be in the future.", "لا يمكن أن يكون تاريخ المصروف في المستقبل."),
            ("expenses.deleteConfirmName", "Delete the expense '{0}'? This cannot be undone.", "هل تريد حذف المصروف '{0}'؟ لا يمكن التراجع عن الحذف."),
            ("expenses.validation.itemTooLong", "The item name cannot exceed {0} characters.", "لا يمكن أن يتجاوز اسم البند {0} حرفاً."),
            ("expenses.validation.amountTooLarge", "The amount cannot exceed {0}.", "لا يمكن أن يتجاوز المبلغ {0}."),
            ("expenses.validation.dateFuture", "The expense date cannot be in the future.", "لا يمكن أن يكون تاريخ المصروف في المستقبل."),

            // ---------------- Reports ----------------
            ("reports.title", "Financial Reports", "التقارير المالية"),
            ("reports.summary", "Report Summary", "ملخص التقرير"),
            ("reports.paymentStatus", "Payment Status", "حالة الدفع"),
            ("reports.dateRange", "Date Range", "الفترة الزمنية"),
            ("reports.totalRevenue", "Total Revenue", "إجمالي الإيرادات"),
            ("reports.totalExpenses", "Total Expenses", "إجمالي المصروفات"),
            ("reports.netIncome", "Net Income", "صافي الدخل"),
            ("reports.byMethod", "Revenue by Payment Method", "الإيرادات حسب طريقة الدفع"),
            ("reports.byDay", "Revenue by Day", "الإيرادات حسب اليوم"),
            ("reports.byDoctor", "Revenue by Doctor", "الإيرادات حسب الطبيب"),
            ("reports.exportExcel", "Export to Excel", "تصدير إلى Excel"),
            ("reports.print", "Print Report", "طباعة التقرير"),
            ("reports.noData", "No data for the selected period.", "لا توجد بيانات للفترة المحددة."),
            ("reports.collected", "Collected", "المحصّل"),
            ("reports.outstanding", "Outstanding", "المستحق"),
            ("reports.invoiceCount", "Invoices", "عدد الفواتير"),
            ("reports.patientCount", "Patients", "عدد المرضى"),
            ("reports.generatedOn", "Generated on", "تم الإنشاء في"),
            ("reports.exportSuccess", "Report exported successfully.", "تم تصدير التقرير بنجاح."),
            ("reports.exportFailed", "Could not export the report.", "تعذّر تصدير التقرير."),
            ("reports.method", "Payment Method", "طريقة الدفع"),
            ("reports.doctor", "Doctor", "الطبيب"),
            ("reports.day", "Day", "اليوم"),
            ("reports.amount", "Amount", "المبلغ"),
            ("reports.count", "Count", "العدد"),
            ("reports.revenue", "Revenue", "الإيرادات"),
            ("reports.expenses", "Expenses", "المصروفات"),
            ("reports.net", "Net", "الصافي"),
            ("reports.printFailed", "Could not print the report.", "تعذّرت طباعة التقرير."),
            ("reports.noClinic", "This account is not attached to a clinic, so it has no financial data. Sign in with a clinic account.", "هذا الحساب غير مرتبط بعيادة، لذلك لا توجد بيانات مالية. سجّل الدخول بحساب عيادة."),
            ("reports.filterStatus", "Payment status", "حالة الدفع"),
            ("reports.filterAllStatuses", "All payment statuses", "كل حالات الدفع"),
            ("reports.generate", "Generate", "عرض التقرير"),
            ("reports.thisMonth", "This month", "هذا الشهر"),
            ("reports.thisYear", "This year", "هذه السنة"),
            ("reports.chartTitle", "Revenue by day", "الإيرادات حسب اليوم"),
            ("reports.chartEmpty", "No revenue to chart for the selected period.", "لا توجد إيرادات لرسمها في الفترة المحددة."),
            ("reports.period", "Period: {0} - {1}", "الفترة: {0} - {1}"),
            ("reports.printTitle", "Financial Report", "التقرير المالي"),
            ("reports.pageNumber", "Page {0}", "صفحة {0}"),
            ("reports.noDoctor", "(No doctor / walk-in)", "(بدون طبيب / زيارة مباشرة)"),
            ("reports.moreRows", "... and {0} more doctor(s); see the Excel export for the full list.", "... و{0} طبيباً آخر؛ راجع تصدير Excel للقائمة الكاملة."),
            ("reports.charged", "Total charged", "إجمالي المستحق على الفواتير"),
            ("reports.excludedCancelled", "Cancelled invoices are excluded from the revenue.", "لا تُحتسب الفواتير الملغاة ضمن الإيرادات."),
            ("reports.filterHint", "Choose a period and press Generate.", "اختر الفترة ثم اضغط عرض التقرير."),
            ("reports.exportDialogFilter", "Excel Workbook (*.xlsx)|*.xlsx", "ملف Excel (*.xlsx)|*.xlsx"),
            ("reports.exportedTo", "The report was saved to: {0}", "تم حفظ التقرير في: {0}"),
            ("reports.validation.rangeTooLong", "The period cannot be longer than {0} days.", "لا يمكن أن تتجاوز الفترة {0} يوماً."),
            ("reports.dateFrom", "From date", "من تاريخ"),
            ("reports.cancelledInvoices", "Cancelled invoices", "الفواتير الملغاة"),
            ("reports.cancelledCount", "Cancelled invoices", "الفواتير الملغاة"),
            ("reports.cancelledTotal", "Cancelled amount", "قيمة الفواتير الملغاة"),
            ("reports.cancelledAt", "Cancellation date", "تاريخ الإلغاء"),
            ("reports.cancelledReason", "Reason", "السبب"),
            ("reports.cancelledBy", "Cancelled by", "ألغاها"),
            ("reports.noCancelledInvoices", "No cancelled invoices in this period.", "لا توجد فواتير ملغاة في هذه الفترة."),
            ("reports.dateTo", "To date", "إلى تاريخ"),

            // ---------------- Clinics ----------------
            ("clinics.title", "Clinics", "العيادات"),
            ("clinics.add", "Add Clinic", "إضافة عيادة"),
            ("clinics.edit", "Edit Clinic", "تعديل العيادة"),
            ("clinics.activate", "Activate", "تفعيل"),
            ("clinics.deactivate", "Deactivate", "تعطيل"),
            ("clinics.name", "Clinic Name", "اسم العيادة"),
            ("clinics.address", "Address", "العنوان"),
            ("clinics.phone", "Phone", "الهاتف"),
            ("clinics.logo", "Logo", "الشعار"),
            ("clinics.isActive", "Active", "نشطة"),
            ("clinics.saved", "Clinic saved.", "تم حفظ العيادة."),
            ("clinics.deleteConfirm", "Deactivate this clinic? Its users will not be able to log in.", "هل تريد تعطيل هذه العيادة؟ لن يتمكن مستخدموها من الدخول."),
            ("clinics.validation.nameRequired", "Clinic name is required.", "اسم العيادة مطلوب."),
            ("clinics.noClinics", "No clinics found.", "لا توجد عيادات."),
            ("clinics.deactivated", "Clinic deactivated.", "تم تعطيل العيادة."),
            ("clinics.activated", "Clinic activated.", "تم تفعيل العيادة."),

            // ---------------- Users ----------------
            ("users.title", "Users", "المستخدمون"),
            ("users.add", "Add User", "إضافة مستخدم"),
            ("users.edit", "Edit User", "تعديل المستخدم"),
            ("users.resetPassword", "Reset Password", "إعادة تعيين كلمة المرور"),
            ("users.fullName", "Full Name", "الاسم بالكامل"),
            ("users.username", "Username", "اسم المستخدم"),
            ("users.password", "Password", "كلمة المرور"),
            ("users.confirmPassword", "Confirm Password", "تأكيد كلمة المرور"),
            ("users.role", "Role", "الصلاحية"),
            ("users.clinic", "Clinic", "العيادة"),
            ("users.isActive", "Active", "نشط"),
            ("users.failedAttempts", "Failed Attempts", "المحاولات الفاشلة"),
            ("users.lockout", "Locked Until", "مقفل حتى"),
            ("users.locked", "Locked", "مقفل"),
            ("users.unlock", "Unlock", "فتح القفل"),
            ("users.saved", "User saved.", "تم حفظ المستخدم."),
            ("users.resetConfirm", "Set a new password for this user?", "هل تريد تعيين كلمة مرور جديدة لهذا المستخدم؟"),
            ("users.newPassword", "New Password", "كلمة المرور الجديدة"),
            ("users.passwordReset", "Password reset successfully.", "تم إعادة تعيين كلمة المرور بنجاح."),
            ("users.passwordMismatch", "Passwords do not match.", "كلمتا المرور غير متطابقتين."),
            ("users.validation.usernameRequired", "Username is required.", "اسم المستخدم مطلوب."),
            ("users.validation.passwordLength", "Password must be at least {0} characters.", "يجب أن تكون كلمة المرور {0} أحرف على الأقل."),
            ("users.validation.roleRequired", "Please select a role.", "يرجى اختيار الصلاحية."),
            ("users.validation.clinicRequired", "Please select a clinic.", "يرجى اختيار العيادة."),
            ("users.validation.usernameExists", "This username is already taken.", "اسم المستخدم مستخدم بالفعل."),
            ("users.noUsers", "No users found.", "لا يوجد مستخدمون."),
            ("users.deleted", "User deleted.", "تم حذف المستخدم."),
            ("users.deactivateConfirm", "Deactivate this user?", "هل تريد تعطيل هذا المستخدم؟"),
            ("users.cannotDeleteSelf", "You cannot deactivate your own account.", "لا يمكنك تعطيل حسابك الشخصي."),
            ("users.roleRestriction", "Doctors can only manage receptionists of their own clinic.", "يمكن للأطباء إدارة موظفي الاستقبال في عيادتهم فقط."),

            // ---------------- Settings ----------------
            ("settings.title", "Settings", "الإعدادات"),
            ("settings.clinicInfo", "Clinic Information", "بيانات العيادة"),
            ("settings.defaultLanguage", "Default Language", "اللغة الافتراضية"),
            ("settings.printer", "Printer Preferences", "إعدادات الطباعة"),
            ("settings.receiptPrinter", "Receipt Printer", "طابعة الإيصالات"),
            ("settings.invoicePrinter", "Invoice Printer", "طابعة الفواتير"),
            ("settings.saved", "Settings saved.", "تم حفظ الإعدادات."),
            ("settings.logoBrowse", "Choose Logo...", "اختيار الشعار..."),
            ("settings.printPreview", "Show print preview", "إظهار معاينة الطباعة"),
            ("settings.thermalWidth", "Thermal receipt width (mm)", "عرض إيصال الطابعة الحرارية (مم)"),
            ("settings.a4", "A4 page size", "مقاس A4"),
            ("settings.autoBackup", "Automatic backup on exit", "نسخ احتياطي تلقائي عند الإغلاق"),
            ("settings.backupFolder", "Backup folder", "مجلد النسخ الاحتياطي"),

            // ---------------- Audit log ----------------
            ("audit.title", "Audit Log", "سجل التدقيق"),
            ("audit.date", "Date", "التاريخ"),
            ("audit.user", "User", "المستخدم"),
            ("audit.action", "Action", "الإجراء"),
            ("audit.table", "Table", "الجدول"),
            ("audit.recordId", "Record", "السجل"),
            ("audit.details", "Details", "التفاصيل"),
            ("audit.filterUser", "User", "المستخدم"),
            ("audit.filterDate", "Date", "التاريخ"),
            ("audit.noEntries", "No audit entries found.", "لا توجد سجلات تدقيق."),

            // ---------------- Backup / restore ----------------
            ("backup.title", "Backup & Restore", "النسخ الاحتياطي والاستعادة"),
            ("backup.backupNow", "Backup Now", "نسخ احتياطي الآن"),
            ("backup.restore", "Restore Database", "استعادة قاعدة البيانات"),
            ("backup.folder", "Backup Folder", "مجلد النسخ الاحتياطي"),
            ("backup.fileName", "Backup File", "ملف النسخة الاحتياطية"),
            ("backup.success", "Backup completed successfully.", "تم إنشاء النسخة الاحتياطية بنجاح."),
            ("backup.failed", "Backup failed: {0}", "فشل النسخ الاحتياطي: {0}"),
            ("backup.restoreConfirm", "Restoring will overwrite the current database. Continue?", "ستؤدي الاستعادة إلى استبدال قاعدة البيانات الحالية. هل تريد المتابعة؟"),
            ("backup.selectFile", "Select a backup file", "اختر ملف النسخة الاحتياطية"),
            ("backup.inProgress", "Operation in progress...", "جارٍ تنفيذ العملية..."),
            ("backup.restoreSuccess", "Database restored successfully. Restart the application.", "تم استعادة قاعدة البيانات بنجاح. أعد تشغيل التطبيق."),
            ("backup.restoreFailed", "Restore failed: {0}", "فشلت الاستعادة: {0}"),

            // ---------------- Messages ----------------
            ("msg.error", "An unexpected error occurred. The details were written to the log file.", "حدث خطأ غير متوقع. تم تسجيل التفاصيل في ملف السجل."),
            ("msg.errorDetails", "Details: {0}", "التفاصيل: {0}"),
            ("msg.saveSuccess", "Saved successfully.", "تم الحفظ بنجاح."),
            ("msg.deleteSuccess", "Deleted successfully.", "تم الحذف بنجاح."),
            ("msg.updateSuccess", "Updated successfully.", "تم التحديث بنجاح."),
            ("msg.confirmDelete", "Are you sure you want to delete this record?", "هل أنت متأكد من حذف هذا السجل؟"),
            ("msg.noPermission", "You do not have permission to perform this action.", "ليس لديك صلاحية لتنفيذ هذا الإجراء."),
            ("msg.connectionFailed", "Could not connect to the database.", "تعذّر الاتصال بقاعدة البيانات."),
            ("msg.invalidInput", "Please check the entered data.", "يرجى مراجعة البيانات المدخلة."),
            ("msg.notFound", "The requested record was not found.", "لم يتم العثور على السجل المطلوب."),
            ("msg.dataLoadFailed", "Could not load data.", "تعذّر تحميل البيانات."),
            ("msg.printFailed", "Printing failed.", "فشلت الطباعة."),
            ("msg.accessDenied", "Access denied.", "تم رفض الوصول."),
            ("msg.loggedOut", "You have been logged out.", "تم تسجيل الخروج."),
            ("msg.validationFailed", "Please correct the highlighted fields.", "يرجى تصحيح الحقول المحددة."),
            ("msg.operationFailed", "The operation could not be completed.", "تعذّر إكمال العملية."),
            ("msg.sessionExpired", "The session has expired. Please sign in again.", "انتهت الجلسة. يرجى تسجيل الدخول مرة أخرى."),
            ("msg.duplicateRecord", "This record already exists.", "هذا السجل موجود بالفعل."),
            ("msg.deleteFailed", "Could not delete the record.", "تعذّر حذف السجل."),
            ("msg.unsavedChanges", "You have unsaved changes. Discard them?", "لديك تغييرات غير محفوظة. هل تريد تجاهلها؟"),
            ("msg.exportSuccess", "Exported successfully.", "تم التصدير بنجاح."),
            ("msg.exportFailed", "Export failed.", "فشل التصدير."),

            // ---------------- Grid / paging ----------------
            ("grid.pageInfo", "Page {0} of {1}", "صفحة {0} من {1}"),
            ("grid.rowsCount", "{0} record(s)", "{0} سجل"),
            ("grid.selectRow", "Please select a row first.", "يرجى اختيار سجل أولاً."),
            ("grid.noSelection", "No row selected.", "لم يتم اختيار أي سجل."),
            ("grid.loadingMore", "Loading more...", "جارٍ التحميل..."),

            // ---------------- Billing totals bar (whole filtered set) ----------------
            ("billing.summaryCount", "{0} invoice(s)", "{0} فاتورة"),
            ("billing.summaryTotal", "Total: {0}", "الإجمالي: {0}"),
            ("billing.summaryPaid", "Paid: {0}", "المدفوع: {0}"),
            ("billing.summaryRemaining", "Remaining: {0}", "المتبقي: {0}"),
            ("ui.searchResults", "Search results", "نتائج البحث"),
            ("ui.showing",     "Showing {0} - {1} of {2}",   "عرض {0} - {1} من {2}"),

            ("ui.loading",     "Loading\u2026",               "جارٍ التحميل\u2026"),
            ("ui.empty",       "No data to display.",         "لا توجد بيانات للعرض."),

            // ---------------- Validation ----------------
            ("validation.required", "This field is required.", "هذا الحقل مطلوب."),
            ("validation.invalidNumber", "Please enter a valid number.", "يرجى إدخال رقم صحيح."),
            ("validation.invalidDate", "Please enter a valid date.", "يرجى إدخال تاريخ صحيح."),
            ("validation.maxLength", "Maximum length is {0} characters.", "الحد الأقصى للطول {0} حرف."),
            ("validation.positiveNumber", "Value must be greater than zero.", "يجب أن تكون القيمة أكبر من صفر."),
            ("validation.futureDate", "Date cannot be in the future.", "لا يمكن أن يكون التاريخ في المستقبل."),

            // ---------------- Phase 3: login / first-run setup ----------------
            ("login.setupRequired", "The administrator account has no password yet. Please complete the first-run setup.", "لا توجد كلمة مرور لحساب مدير النظام بعد. يرجى إكمال الإعداد الأولي."),
            ("login.clinicInactive", "This clinic is deactivated. Contact the administrator.", "هذه العيادة معطلة. يرجى التواصل مع مدير النظام."),
            ("login.setupNotRequired", "The administrator account is already configured.", "تم إعداد حساب مدير النظام بالفعل."),
            ("login.adminUsername", "Administrator username", "اسم مستخدم مدير النظام"),
            ("login.firstRunHint", "This setup is shown only once. Keep the password in a safe place.", "يظهر هذا الإعداد مرة واحدة فقط. احتفظ بكلمة المرور في مكان آمن."),

            // ---------------- Phase 3: clinics administration ----------------
            ("clinics.validation.nameExists", "Another clinic already uses this name.", "توجد عيادة أخرى بنفس الاسم."),
            ("clinics.cannotDeactivateLast", "At least one clinic must stay active.", "يجب أن تظل عيادة واحدة على الأقل نشطة."),

            // ---------------- Phase 3: users administration ----------------
            ("users.activate", "Activate", "تفعيل"),
            ("users.deactivate", "Deactivate", "تعطيل"),
            ("users.activated", "User activated.", "تم تفعيل المستخدم."),
            ("users.deactivated", "User deactivated.", "تم تعطيل المستخدم."),
            ("users.cannotManage", "You cannot manage this user.", "لا يمكنك إدارة هذا المستخدم."),
            ("users.lastSuperAdmin", "The last active Super Admin cannot be deactivated or demoted.", "لا يمكن تعطيل أو تغيير صلاحية آخر مدير نظام نشط."),
            ("users.unlocked", "Account unlocked.", "تم فتح قفل الحساب."),
            ("users.searchPlaceholder", "Search by name or username...", "بحث بالاسم أو اسم المستخدم..."),
            ("users.passwordHint", "The password must be at least {0} characters.", "كلمة المرور يجب أن تكون {0} أحرف على الأقل."),
            ("users.superAdminNoClinic", "A Super Admin is not tied to a clinic.", "مدير النظام غير مرتبط بعيادة."),
            ("users.resetPasswordFor", "Set a new password for {0}", "تعيين كلمة مرور جديدة للمستخدم {0}"),
            ("users.validation.fullNameRequired", "Full name is required.", "الاسم بالكامل مطلوب."),
            ("users.validation.usernameLength", "The username must be between {0} and {1} characters.", "يجب أن يكون اسم المستخدم بين {0} و {1} حرفاً."),
            ("users.validation.usernameSpaces", "The username cannot contain spaces.", "لا يمكن أن يحتوي اسم المستخدم على مسافات."),

            // ---------------- Phase 3: compact grid headers (users screen) ----------------
            ("users.colUsername", "User", "المستخدم"),
            ("users.colClinic", "Clinic", "العيادة"),
            ("users.colFailed", "Tries", "محاولات"),
            ("users.colCreated", "Created", "أُنشئ في"),
            ("users.colActive", "Status", "الحالة"),
            ("users.colLockout", "Lockout", "مقفل حتى"),

            // ---------------- Phase 4: patients module ----------------
            ("patients.ageYears", "{0} years", "{0} سنة"),
            ("patients.noClinic", "This account is not attached to a clinic, so patient records cannot be shown. Sign in as a clinic user.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن عرض سجلات المرضى. سجّل الدخول بمستخدم تابع لعيادة."),
            ("patients.validation.genderRequired", "Please select a gender.", "يرجى اختيار النوع."),
            ("patients.validation.dobTooOld", "Date of birth is not realistic (older than {0} years).", "تاريخ الميلاد غير واقعي (أقدم من {0} سنة)."),
            ("patients.duplicatePhoneConfirm", "Another patient already uses this phone number: {0}\nDo you want to save anyway?", "يوجد مريض آخر بنفس رقم الهاتف: {0}\nهل تريد الحفظ على أي حال؟"),
            ("patients.profileTitle", "Patient Profile: {0}", "ملف المريض: {0}"),
            ("patients.prescriptionsHidden", "Prescription details are not available for your role.", "تفاصيل الروشتات غير متاحة لصلاحيتك."),
            ("patients.filesHidden", "Patient files are not available for your role.", "ملفات المريض غير متاحة لصلاحيتك."),
            ("patients.pageSizeHint", "50 patients per page", "50 مريضاً في الصفحة"),
            ("patients.bmiNone", "Not calculated", "غير محسوب"),

            // ---------------- Phase 5: appointments module ----------------
            ("appointments.searchPlaceholder", "Search by patient name, phone or file number...", "ابحث باسم المريض أو رقم الهاتف أو رقم الملف..."),
            ("appointments.filterAllDoctors", "All doctors", "كل الأطباء"),
            ("appointments.filterAllStatuses", "All statuses", "كل الحالات"),
            ("appointments.allDates", "All dates", "كل التواريخ"),
            ("appointments.dateFilterHint", "Clear the date checkbox to show all days.", "أزل تحديد مربع التاريخ لعرض كل الأيام."),
            ("appointments.pageSizeHint", "50 appointments per page", "50 موعداً في الصفحة"),
            ("appointments.noClinic", "This account is not attached to a clinic, so appointments cannot be shown. Sign in as a clinic user.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن عرض المواعيد. سجّل الدخول بمستخدم تابع لعيادة."),
            ("appointments.time", "Time", "الوقت"),
            ("appointments.patientPhone", "Phone", "الهاتف"),
            ("appointments.selectPatient", "Select a patient", "اختر مريضاً"),
            ("appointments.patientSearchHint", "Type a name or a phone number, then press Enter.", "اكتب الاسم أو رقم الهاتف ثم اضغط Enter."),
            ("appointments.selectedPatient", "Selected patient: {0}", "المريض المختار: {0}"),
            ("appointments.noPatientSelected", "No patient selected yet.", "لم يتم اختيار مريض بعد."),
            ("appointments.choose", "Choose", "اختيار"),
            ("appointments.checkInConfirm", "Mark {0} as arrived?", "هل تريد تسجيل حضور {0}؟"),
            ("appointments.completeConfirm", "Complete the visit of {0}?", "هل تريد إنهاء زيارة {0}؟"),
            ("appointments.noShowConfirm", "Mark {0} as no-show?", "هل تريد تسجيل عدم حضور {0}؟"),
            ("appointments.checkInSuccess", "Patient marked as arrived.", "تم تسجيل حضور المريض."),
            ("appointments.completedSuccess", "Visit completed.", "تم إنهاء الزيارة."),
            ("appointments.noShowSuccess", "Marked as no-show.", "تم تسجيل عدم الحضور."),
            ("appointments.statusChanged", "Appointment status updated.", "تم تحديث حالة الموعد."),
            ("appointments.invalidTransition", "This status change is not allowed from the current status.", "لا يمكن تغيير الحالة إلى هذه القيمة من الحالة الحالية."),
            ("appointments.validation.invalidStatus", "Unknown appointment status.", "حالة الموعد غير معروفة."),
            ("appointments.validation.pastDate", "The appointment date cannot be in the past.", "لا يمكن أن يكون موعد الحجز في الماضي."),
            ("appointments.validation.dateTooFar", "The appointment date cannot be more than {0} days ahead.", "لا يمكن أن يكون الموعد أبعد من {0} يوماً."),
            ("appointments.validation.visitTypeRequired", "Please select a visit type.", "يرجى اختيار نوع الزيارة."),
            ("appointments.validation.patientNotFound", "The selected patient was not found in this clinic.", "المريض المختار غير موجود في هذه العيادة."),
            ("appointments.validation.doctorInvalid", "The selected doctor is not an active doctor of this clinic.", "الطبيب المختار غير نشط أو لا ينتمي لهذه العيادة."),
            ("appointments.notEditable", "Completed or cancelled appointments cannot be edited.", "لا يمكن تعديل المواعيد المكتملة أو الملغاة."),
            ("appointments.noDoctors", "No active doctors in this clinic.", "لا يوجد أطباء نشطون في هذه العيادة."),
            ("appointments.examTypePlaceholder", "e.g. Blood test", "مثال: تحليل دم"),
            ("appointments.createInvoice", "Create Invoice", "إنشاء فاتورة"),
            ("appointments.checkInFirst", "Check the patient in before creating an invoice.", "سجّل حضور المريض قبل إنشاء الفاتورة."),
            ("appointments.openInvoiceNow", "Patient arrived. Open the invoice for {0} now?", "حضر المريض. هل تريد فتح فاتورة {0} الآن؟"),
            ("appointments.invoiceNotConnected", "The invoice dialog is connected in the next phase (Billing). The patient is checked in and ready for billing.", "يتم ربط شاشة الفاتورة في المرحلة التالية (الفواتير). تم تسجيل حضور المريض وهو جاهز للفوترة."),
            ("appointments.invoiceHint", "Invoices are created from the Billing module.", "تُنشأ الفواتير من قسم الفواتير."),
            ("appointments.editStatusHint", "Use the status buttons to change the appointment status.", "استخدم أزرار الحالة لتغيير حالة الموعد."),
            ("appointments.queuePosition", "#", "#"),
            ("appointments.queueToday", "Today's appointments: {0}", "مواعيد اليوم: {0}"),
            ("appointments.queueFor", "Queue of {0}", "طابور {0}"),

            // ---- Phase 7: prescriptions ----
            ("prescriptions.noClinic", "This account is not attached to a clinic, so prescriptions cannot be written. Sign in as a clinic user.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن كتابة الروشتات. سجّل الدخول بمستخدم تابع لعيادة."),
            ("prescriptions.pageSizeHint", "50 prescriptions per page", "50 روشتة في الصفحة"),
            ("prescriptions.searchPlaceholder", "Search by patient name, phone or file number...", "ابحث باسم المريض أو رقم الهاتف أو رقم الملف..."),
            ("prescriptions.patientHint", "Search by name or phone, then pick the patient from the list.", "ابحث بالاسم أو رقم الهاتف ثم اختر المريض من القائمة."),
            ("prescriptions.selectedPatient", "Patient: {0}", "المريض: {0}"),
            ("prescriptions.noPatientSelected", "No patient selected. Pick a patient to view the history or write a prescription.", "لم يتم اختيار مريض. اختر مريضاً لعرض السجل أو كتابة روشتة."),
            ("prescriptions.allergyBanner", "ALLERGY WARNING: {0}", "تنبيه حساسية: {0}"),
            ("prescriptions.chronicBanner", "Chronic diseases: {0}", "الأمراض المزمنة: {0}"),
            ("prescriptions.noAllergies", "No known allergies recorded.", "لا توجد حساسية مسجلة."),
            ("prescriptions.editorTitle", "New Prescription", "روشتة جديدة"),
            ("prescriptions.historyTitle", "Prescription History", "سجل الروشتات"),
            ("prescriptions.historyHint", "Select a prescription to view its medicines.", "اختر روشتة لعرض أدويتها."),
            ("prescriptions.view", "View", "عرض"),
            ("prescriptions.itemCount", "Medicines", "عدد الأدوية"),
            ("prescriptions.addItemTitle", "Add Medicine", "إضافة دواء"),
            ("prescriptions.editItemTitle", "Edit Medicine", "تعديل الدواء"),
            ("prescriptions.removeConfirm", "Remove {0} from this prescription?", "هل تريد إزالة {0} من هذه الروشتة؟"),
            ("prescriptions.itemsEmpty", "No medicines added yet.", "لم تُضف أدوية بعد."),
            ("prescriptions.allergyBlocked", "The medicine was NOT added because of the allergy warning.", "لم يُضف الدواء بسبب تنبيه الحساسية."),
            ("prescriptions.allergyConfirmed", "Allergy warning confirmed and recorded in the audit log.", "تم تأكيد تنبيه الحساسية وتسجيله في سجل التدقيق."),
            ("prescriptions.freeTextHint", "If the medicine is not in the dictionary, type its name; it is saved as free text.", "إذا لم يكن الدواء في الدليل فاكتب اسمه؛ سيُحفظ كنص حر."),
            ("prescriptions.medicineNotFound", "Not found in the dictionary - saved as free text.", "غير موجود في الدليل - سيُحفظ كنص حر."),
            ("prescriptions.saveMedicine", "Save Medicine", "حفظ الدواء"),
            ("prescriptions.saveMedicineTitle", "Save Medicine to Dictionary", "حفظ الدواء في دليل الأدوية"),
            ("prescriptions.saveMedicineHint", "This medicine is not in the dictionary. Press Save Medicine to add it.", "هذا الدواء غير موجود في الدليل. اضغط حفظ الدواء لإضافته."),
            ("prescriptions.medicineSaved", "The medicine was saved to the dictionary.", "تم حفظ الدواء في الدليل."),
            ("prescriptions.detailsTitle", "Prescription #{0}", "روشتة رقم {0}"),
            ("prescriptions.validation.patientRequired", "Please select a patient first.", "يرجى اختيار المريض أولاً."),
            ("prescriptions.selectPatientFirst", "Select a patient before adding medicines.", "اختر المريض قبل إضافة الأدوية."),
            ("prescriptions.diagnosisPlaceholder", "e.g. Acute pharyngitis", "مثال: التهاب حلق حاد"),
            ("prescriptions.notesPlaceholder", "Additional notes for the patient...", "ملاحظات إضافية للمريض..."),
            ("prescriptions.dosePlaceholder", "e.g. 1 tablet", "مثال: قرص واحد"),
            ("prescriptions.frequencyPlaceholder", "e.g. twice daily", "مثال: مرتان يومياً"),
            ("prescriptions.durationPlaceholder", "e.g. 5 days", "مثال: 5 أيام"),
            ("prescriptions.instructionsPlaceholder", "e.g. after meals", "مثال: بعد الأكل"),
            ("prescriptions.allergyCheckHint", "Every medicine is compared with the patient's allergies before it is added.", "تتم مقارنة كل دواء بحساسية المريض قبل إضافته."),
            ("prescriptions.countLabel", "{0} medicine(s)", "{0} دواء"),
            ("prescriptions.printNow", "Print the prescription now?", "هل تريد طباعة الروشتة الآن؟"),
            ("prescriptions.patient", "Patient", "المريض"),
            ("prescriptions.rxTitle", "Prescription", "روشتة طبية"),
            ("prescriptions.rxNumber", "Prescription No.", "رقم الروشتة"),
            ("prescriptions.doctorSignature", "Doctor's signature", "توقيع الطبيب"),
            ("prescriptions.printA5", "Print A5", "طباعة A5"),
            ("prescriptions.printA4", "Print A4", "طباعة A4"),
            ("prescriptions.reprint", "Reprint", "إعادة الطباعة"),
            ("prescriptions.printFailed", "The prescription could not be printed. Check the printer.", "تعذّرت طباعة الروشتة. تحقق من الطابعة."),

            // ---- Phase 7 - Part 2: medicine dictionary ----
            ("medicines.sharedHint", "The medicine dictionary is shared by all clinics of the system.", "دليل الأدوية مشترك بين جميع عيادات النظام."),
            ("medicines.nameHint", "The English trade name is required. The Arabic name and the other fields are optional.", "الاسم التجاري الإنجليزي مطلوب. الاسم العربي وباقي الحقول اختيارية."),
            ("medicines.pageSizeHint", "50 medicines per page", "50 دواءً في الصفحة"),
            ("medicines.totalCount", "{0} medicines in the dictionary", "{0} دواءً في الدليل"),
            ("medicines.deleteConfirmName", "Delete '{0}' from the dictionary? Old prescriptions keep the name.", "هل تريد حذف '{0}' من الدليل؟ الروشتات القديمة تحتفظ بالاسم."),

            // ---- Phase 7 - Part 3: patient files ----
            ("files.noClinic", "This account is not attached to a clinic, so patient files cannot be shown. Sign in as a clinic user.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن عرض ملفات المرضى. سجّل الدخول بمستخدم تابع لعيادة."),
            ("files.patientHint", "Search the patient by name or phone, then choose a patient to manage the files.", "ابحث عن المريض بالاسم أو رقم الهاتف ثم اختر المريض لإدارة ملفاته."),
            ("files.searchPlaceholder", "Search by patient name, phone or file number...", "ابحث باسم المريض أو رقم الهاتف أو رقم الملف..."),
            ("files.selectPatient", "Select a patient to see the files.", "اختر مريضاً لعرض الملفات."),
            ("files.uploadHint", "Files of {0}. Upload, open, export or delete them here.", "ملفات {0}. يمكنك رفعها أو فتحها أو تصديرها أو حذفها من هنا."),
            ("files.countLabel", "{0} file(s) - {1} in total", "{0} ملف - الحجم الإجمالي {1}"),
            ("files.size", "Size", "الحجم"),
            ("files.saveAs", "Save As", "حفظ باسم"),
            ("files.uploadTitle", "Upload Patient File", "رفع ملف مريض"),
            ("files.uploadTo", "Upload a file to: {0}", "رفع ملف للمريض: {0}"),
            ("files.filePath", "File", "الملف"),
            ("files.browse", "Browse...", "استعراض..."),
            ("files.limits", "Allowed types: JPG, PNG or PDF - maximum size 10 MB.", "الأنواع المسموحة: JPG أو PNG أو PDF - الحد الأقصى 10 ميجابايت."),
            ("files.selectedInfo", "Selected: {0} ({1})", "المحدد: {0} ({1})"),
            ("files.selectFile", "Choose a file first.", "اختر ملفاً أولاً."),
            ("files.openFilter", "Images and PDF (*.jpg;*.jpeg;*.png;*.pdf)|*.jpg;*.jpeg;*.png;*.pdf|All files (*.*)|*.*", "الصور و PDF (*.jpg;*.jpeg;*.png;*.pdf)|*.jpg;*.jpeg;*.png;*.pdf|كل الملفات (*.*)|*.*"),
            ("files.saveFilter", "All files (*.*)|*.*", "كل الملفات (*.*)|*.*"),
            ("files.previewTitle", "File Preview", "معاينة الملف"),
            ("files.fitToWindow", "Fit to window", "ملاءمة النافذة"),
            ("files.actualSize", "Actual size", "الحجم الأصلي"),
            ("files.openExternally", "Open with default app", "فتح بالتطبيق الافتراضي"),
            ("files.cannotPreview", "This file cannot be previewed inside the application.", "لا يمكن معاينة هذا الملف داخل البرنامج."),
            ("files.openFailed", "The file could not be opened.", "تعذّر فتح الملف."),
            ("files.sourceMissing", "The selected file does not exist or cannot be read.", "الملف المحدد غير موجود أو لا يمكن قراءته."),
            ("files.readFailed", "The selected file could not be read. Close it in other programs and try again.", "تعذّرت قراءة الملف المحدد. أغلقه في البرامج الأخرى وحاول مرة أخرى."),
            ("files.emptyFile", "The selected file is empty.", "الملف المحدد فارغ."),
            ("files.targetRequired", "Choose where to save the file.", "اختر مكان حفظ الملف."),
            ("files.exported", "The file was saved to the selected folder.", "تم حفظ الملف في المجلد المحدد."),
            ("files.exportFailed", "The file could not be saved to the selected folder.", "تعذّر حفظ الملف في المجلد المحدد."),
            ("files.deleteConfirmName", "Delete '{0}' permanently?", "هل تريد حذف '{0}' نهائياً؟"),

            // ---------------- Phase 9: settings screen ----------------
            ("settings.noClinic", "This account is not attached to a clinic, so the clinic information cannot be edited. The application preferences below can still be changed.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن تعديل بيانات العيادة. يمكن تغيير إعدادات البرنامج بالأسفل."),
            ("settings.languageHint", "The language is applied immediately and saved for the next start.", "يتم تطبيق اللغة فوراً وحفظها للبدء التالي."),
            ("settings.printersHint", "Leave a printer empty to use the Windows default printer.", "اترك الطابعة فارغة لاستخدام طابعة ويندوز الافتراضية."),
            ("settings.systemDefaultPrinter", "(Windows default)", "(الافتراضية في ويندوز)"),
            ("settings.folderBrowse", "Choose Folder...", "اختيار مجلد..."),
            ("settings.logoHint", "PNG, JPG or BMP file. The logo is printed on invoices and prescriptions.", "ملف PNG أو JPG أو BMP. يُطبع الشعار على الفواتير والروشتات."),
            ("settings.backupHint", "When automatic backup is enabled, a timestamped .bak file is created in this folder every time the application closes.", "عند تفعيل النسخ التلقائي يتم إنشاء ملف .bak بالتاريخ والوقت في هذا المجلد عند كل إغلاق للبرنامج."),
            ("settings.backupFolderRequired", "Choose a backup folder when automatic backup is enabled.", "اختر مجلد النسخ الاحتياطي عند تفعيل النسخ التلقائي."),
            ("settings.invalidFolder", "The backup folder is not valid or cannot be created.", "مجلد النسخ الاحتياطي غير صالح أو لا يمكن إنشاؤه."),
            ("settings.invalidLanguage", "Unknown language.", "لغة غير معروفة."),
            ("settings.reloadPrinters", "Reload printers", "إعادة تحميل الطابعات"),
            ("settings.clinicSaved", "Clinic information saved.", "تم حفظ بيانات العيادة."),
            ("settings.applicationSaved", "Application settings saved.", "تم حفظ إعدادات البرنامج."),

            // ---------------- Phase 10: UI themes ----------------
            ("settings.themeSection", "Appearance", "المظهر"),
            ("settings.theme", "Theme", "مظهر الواجهة"),
            ("settings.themeHint", "The theme is applied immediately and saved to your account.", "يُطبَّق المظهر فوراً ويُحفظ لحسابك."),
            ("settings.themeSaved", "Theme saved.", "تم حفظ المظهر."),
            ("settings.personalSection", "Personal Preferences", "التفضيلات الشخصية"),
            ("settings.personalHint", "The theme and the time format are saved to your account; the language is applied immediately.", "يتم حفظ المظهر وتنسيق الوقت في حسابك، ويتم تطبيق اللغة فوراً."),
            ("settings.timeFormat", "Time format", "تنسيق الوقت"),
            ("settings.timeFormat12", "12-hour (AM/PM)", "١٢ ساعة (ص/م)"),
            ("settings.timeFormat24", "24-hour", "٢٤ ساعة"),
            ("settings.timeFormatSaved", "Time format saved.", "تم حفظ تنسيق الوقت."),
            ("settings.invalidTimeFormat", "Unknown time format.", "تنسيق وقت غير معروف."),
            ("settings.invalidTheme", "Unknown theme.", "مظهر غير معروف."),
            ("theme.green", "Green", "أخضر"),
            ("theme.graphite", "Graphite", "جرافيت"),
            ("theme.teal", "Teal", "تركوازي"),
            ("theme.slate", "Slate", "أردوازي"),
            ("theme.burgundy", "Burgundy", "عنابي"),

            // ---------------- Phase 9: audit log viewer ----------------
            ("audit.dateFrom", "From date", "من تاريخ"),
            ("audit.dateTo", "To date", "إلى تاريخ"),
            ("audit.allActions", "All actions", "كل الإجراءات"),
            ("audit.searchPlaceholder", "Search by user, action, table or details...", "ابحث بالمستخدم أو الإجراء أو الجدول أو التفاصيل..."),
            ("audit.pageSizeHint", "100 entries per page", "100 سجل في الصفحة"),
            ("audit.filterHint", "Clear a date checkbox to remove that limit.", "أزل تحديد مربع التاريخ لإلغاء هذا الحد."),
            ("audit.system", "System", "النظام"),
            ("audit.time", "Time", "الوقت"),
            ("audit.recordNumber", "Record #", "رقم السجل"),
            ("audit.action.Login", "Login", "تسجيل دخول"),
            ("audit.action.LoginFailed", "Failed login", "محاولة دخول فاشلة"),
            ("audit.action.LoginLocked", "Account locked", "تم قفل الحساب"),
            ("audit.action.Logout", "Logout", "تسجيل خروج"),
            ("audit.action.PasswordReset", "Password reset", "إعادة تعيين كلمة المرور"),
            ("audit.action.FirstRunSetup", "First-run setup", "الإعداد الأولي"),
            ("audit.action.UserCreated", "User created", "إنشاء مستخدم"),
            ("audit.action.UserUpdated", "User updated", "تعديل مستخدم"),
            ("audit.action.UserActivated", "User activated", "تفعيل مستخدم"),
            ("audit.action.UserDeactivated", "User deactivated", "تعطيل مستخدم"),
            ("audit.action.UserUnlocked", "User unlocked", "فتح قفل مستخدم"),
            ("audit.action.ClinicCreated", "Clinic created", "إنشاء عيادة"),
            ("audit.action.ClinicUpdated", "Clinic updated", "تعديل عيادة"),
            ("audit.action.ClinicActivated", "Clinic activated", "تفعيل عيادة"),
            ("audit.action.ClinicDeactivated", "Clinic deactivated", "تعطيل عيادة"),
            ("audit.action.PatientCreated", "Patient created", "إضافة مريض"),
            ("audit.action.PatientUpdated", "Patient updated", "تعديل مريض"),
            ("audit.action.PatientDeleted", "Patient deleted", "حذف مريض"),
            ("audit.action.AppointmentCreated", "Appointment booked", "حجز موعد"),
            ("audit.action.AppointmentUpdated", "Appointment updated", "تعديل موعد"),
            ("audit.action.AppointmentStatusChanged", "Appointment status changed", "تغيير حالة موعد"),
            ("audit.action.InvoiceCreated", "Invoice created", "إنشاء فاتورة"),
            ("audit.action.InvoicePaymentCollected", "Payment collected", "تحصيل دفعة"),
            ("audit.action.InvoiceCancelled", "Invoice cancelled", "إلغاء فاتورة"),
            ("audit.action.PrescriptionCreated", "Prescription saved", "حفظ روشتة"),
            ("audit.action.PrescriptionAllergyWarning", "Allergy warning", "تنبيه حساسية"),
            ("audit.action.PrescriptionAllergyOverride", "Allergy warning overridden", "تجاوز تنبيه الحساسية"),
            ("audit.action.MedicineCreated", "Medicine added", "إضافة دواء"),
            ("audit.action.MedicineUpdated", "Medicine updated", "تعديل دواء"),
            ("audit.action.MedicineDeleted", "Medicine deleted", "حذف دواء"),
            ("audit.action.PatientFileUploaded", "Patient file uploaded", "رفع ملف مريض"),
            ("audit.action.PatientFileDeleted", "Patient file deleted", "حذف ملف مريض"),
            ("audit.action.PatientFileExported", "Patient file exported", "تصدير ملف مريض"),
            ("audit.action.ExpenseCreated", "Expense added", "إضافة مصروف"),
            ("audit.action.ExpenseUpdated", "Expense updated", "تعديل مصروف"),
            ("audit.action.ExpenseDeleted", "Expense deleted", "حذف مصروف"),
            ("audit.action.ReportExported", "Report exported", "تصدير تقرير"),
            ("audit.action.SettingsUpdated", "Settings updated", "تعديل الإعدادات"),
            ("audit.action.ClinicSettingsUpdated", "Clinic settings updated", "تعديل إعدادات العيادة"),
            ("audit.action.BackupCreated", "Backup created", "إنشاء نسخة احتياطية"),
            ("audit.action.DatabaseRestored", "Database restored", "استعادة قاعدة البيانات"),
            ("audit.action.TimeFormatChanged", "Time format changed", "تم تغيير تنسيق الوقت"),
            ("audit.action.ThemeChanged", "Theme changed", "تغيير مظهر الواجهة"),

            // ---------------- Phase 9: backup / restore ----------------
            ("backup.currentFolder", "Current backup folder: {0}", "مجلد النسخ الاحتياطي الحالي: {0}"),
            ("backup.noFolder", "Choose a backup folder first.", "اختر مجلد النسخ الاحتياطي أولاً."),
            ("backup.openFolder", "Open Folder", "فتح المجلد"),
            ("backup.restoreTitle", "Restore Database", "استعادة قاعدة البيانات"),
            ("backup.restoreWarning", "All current data will be replaced by the contents of the backup file. This cannot be undone.", "سيتم استبدال كل البيانات الحالية بمحتوى ملف النسخة الاحتياطية. لا يمكن التراجع عن هذه العملية."),
            ("backup.restoreNow", "Restore Now", "استعادة الآن"),
            ("backup.confirmAgain", "Restore the database now? Every user must close the application.", "هل تريد استعادة قاعدة البيانات الآن؟ يجب أن يغلق كل المستخدمين البرنامج."),
            ("backup.restartRequired", "The application will be closed so the restored database is used on the next start.", "سيتم إغلاق البرنامج حتى تُستخدم قاعدة البيانات المستعادة عند التشغيل التالي."),
            ("backup.restoring", "Restoring the database, please wait...", "جارٍ استعادة قاعدة البيانات، يرجى الانتظار..."),
            ("backup.backingUp", "Creating the backup, please wait...", "جارٍ إنشاء النسخة الاحتياطية، يرجى الانتظار..."),
            ("backup.fileMissing", "The selected backup file does not exist.", "ملف النسخة الاحتياطية المحدد غير موجود."),
            ("backup.invalidFile", "Choose a backup file (*.bak).", "اختر ملف نسخة احتياطية (*.bak)."),
            ("backup.noFiles", "No backup files in this folder.", "لا توجد نسخ احتياطية في هذا المجلد."),
            ("backup.fileList", "Backups in the folder", "النسخ الاحتياطية في المجلد"),
            ("backup.sizeColumn", "Size", "الحجم"),
            ("backup.createdColumn", "Created", "تاريخ الإنشاء"),
            ("backup.autoHint", "Automatic backup on exit uses the folder above.", "النسخ التلقائي عند الإغلاق يستخدم المجلد أعلاه."),
            ("backup.autoBackupDone", "Automatic backup created: {0}", "تم إنشاء النسخة الاحتياطية التلقائية: {0}"),
            ("backup.autoBackupSkipped", "Automatic backup skipped: choose a backup folder in the settings.", "تم تجاهل النسخ التلقائي: اختر مجلد النسخ الاحتياطي من الإعدادات."),
            ("backup.iUnderstand", "I understand the current data will be replaced.", "أفهم أن البيانات الحالية سيتم استبدالها."),
            ("backup.serverPathHint", "The backup folder must be a path on the SQL Server computer and writable by the SQL Server service account.", "يجب أن يكون مجلد النسخ الاحتياطي مساراً على جهاز SQL Server وقابلاً للكتابة بواسطة حساب خدمة SQL Server."),

            // ---------------- Phase 9: global error handler ----------------
            ("msg.unexpectedErrorHint", "The error was written to the log file: {0}", "تم تسجيل الخطأ في ملف السجل: {0}"),
            ("msg.errorRestart", "Close and restart the application if the problem continues.", "أغلق البرنامج وأعد تشغيله إذا استمرت المشكلة."),
            ("msg.errorContinue", "The application will try to continue. Save your work and restart if the problem continues.", "سيحاول البرنامج الاستمرار. احفظ عملك وأعد التشغيل إذا استمرت المشكلة."),

            // ---------------- Password recovery with a recovery key ----------------
            ("login.forgotPassword", "Forgot password?", "نسيت كلمة المرور؟"),
            ("recovery.title", "Password Recovery", "استعادة كلمة المرور"),
            ("recovery.subtitle", "Enter your username, your recovery key and a new password.", "أدخل اسم المستخدم ومفتاح الاستعادة وكلمة المرور الجديدة."),
            ("recovery.keyLabel", "Recovery key", "مفتاح الاستعادة"),
            ("recovery.keyPlaceholder", "XXXX-XXXX-XXXX-XXXX-XXXX-XXXX", "XXXX-XXXX-XXXX-XXXX-XXXX-XXXX"),
            ("recovery.keyHint", "Type the key exactly as you wrote it down; dashes and spaces are ignored.", "اكتب المفتاح كما كتبته تماماً؛ يتم تجاهل الشرطات والمسافات."),
            ("recovery.submit", "Reset Password", "إعادة تعيين كلمة المرور"),
            ("recovery.required", "Please enter the username, the recovery key and the new password twice.", "يرجى إدخال اسم المستخدم ومفتاح الاستعادة وكلمة المرور الجديدة مرتين."),
            ("recovery.invalid", "The username or the recovery key is incorrect.", "اسم المستخدم أو مفتاح الاستعادة غير صحيح."),
            ("recovery.locked", "Too many wrong recovery attempts. Try again in {0} minute(s).", "محاولات استعادة خاطئة كثيرة. حاول مرة أخرى بعد {0} دقيقة."),
            ("recovery.receptionist", "A receptionist account cannot use password recovery. Ask the doctor to reset the password from the Users screen.", "لا يمكن لحساب موظف الاستقبال استخدام استعادة كلمة المرور. اطلب من الطبيب إعادة تعيين كلمة المرور من شاشة المستخدمين."),
            ("recovery.success", "The password was changed. Sign in with your new password.", "تم تغيير كلمة المرور. سجّل الدخول بكلمة المرور الجديدة."),
            ("recovery.notAllowed", "Password recovery is only available for doctor and administrator accounts.", "استعادة كلمة المرور متاحة لحسابات الأطباء ومدير النظام فقط."),
            ("recovery.wrongPassword", "The current password is incorrect.", "كلمة المرور الحالية غير صحيحة."),
            ("recovery.currentPassword", "Current password", "كلمة المرور الحالية"),
            ("recovery.currentPasswordRequired", "Enter your current password first.", "أدخل كلمة المرور الحالية أولاً."),
            ("recovery.currentPasswordHint", "For your security, confirm your current password before a new recovery key is generated.", "لأمان حسابك، أكّد كلمة المرور الحالية قبل إنشاء مفتاح استعادة جديد."),
            ("recovery.requestTitle", "Confirm Your Password", "تأكيد كلمة المرور"),
            ("recovery.section", "Account recovery", "استعادة الحساب"),
            ("recovery.settingsHint", "The recovery key lets you reset your password from the login screen if you forget it. It is shown only once.", "مفتاح الاستعادة يتيح لك إعادة تعيين كلمة المرور من شاشة الدخول إذا نسيتها. يُعرض مرة واحدة فقط."),
            ("recovery.generateNew", "Generate new recovery key", "إنشاء مفتاح استعادة جديد"),
            ("recovery.generated", "A new recovery key was generated. The previous key no longer works.", "تم إنشاء مفتاح استعادة جديد. المفتاح السابق لم يعد صالحاً."),
            ("recovery.onceWarning", "This key is shown ONLY ONCE. Write it down now and keep it in a safe place; it cannot be recovered later.", "يُعرض هذا المفتاح مرة واحدة فقط. اكتبه الآن واحتفظ به في مكان آمن؛ لا يمكن استعادته لاحقاً."),
            ("recovery.keyFor", "Recovery key of: {0}", "مفتاح استعادة الحساب: {0}"),
            ("recovery.copy", "Copy", "نسخ"),
            ("recovery.copied", "The key was copied to the clipboard.", "تم نسخ المفتاح إلى الحافظة."),
            ("recovery.print", "Print", "طباعة"),
            ("recovery.printTitle", "Recovery Key", "مفتاح الاستعادة"),
            ("recovery.printHint", "Keep this paper in a safe place. Anybody who knows this key can change the password.", "احتفظ بهذه الورقة في مكان آمن. من يعرف هذا المفتاح يمكنه تغيير كلمة المرور."),
            ("recovery.printedOn", "Printed on {0}", "تمت الطباعة في {0}"),
            ("recovery.iSaved", "I saved the recovery key in a safe place", "لقد حفظت مفتاح الاستعادة في مكان آمن"),
            ("recovery.savedRequired", "Please confirm that you saved the key before closing this window.", "يرجى تأكيد حفظ المفتاح قبل إغلاق هذه النافذة."),
            ("audit.action.RecoveryKeyGenerated", "Recovery key generated", "إنشاء مفتاح استعادة"),
            ("audit.action.RecoveryAttemptFailed", "Failed password recovery", "محاولة استعادة كلمة مرور فاشلة"),
            ("audit.action.RecoveryAttemptLocked", "Password recovery locked", "قفل استعادة كلمة المرور"),
            ("audit.action.RecoverySucceeded", "Password recovered", "استعادة كلمة المرور بنجاح"),

            // ---------------- Phase 14: new booking flow ----------------
            ("booking.stepPatientTitle",   "New Appointment – Select Patient",           "موعد جديد – اختيار المريض"),
            ("booking.choosePatientType",  "Who is this appointment for?",               "لمن هذا الموعد؟"),
            ("booking.existingPatient",    "Existing patient\nمريض قديم",                "مريض قديم\nExisting patient"),
            ("booking.newPatient",         "New patient\nمريض جديد",                     "مريض جديد\nNew patient"),
            ("booking.searchHint",         "Search by name, phone or file number, then press Enter.", "ابحث بالاسم أو رقم الهاتف أو رقم الملف ثم اضغط Enter."),
            ("booking.searchPlaceholder",  "Name, phone or file number...",              "الاسم أو الهاتف أو رقم الملف..."),
            ("booking.continue",           "Continue →",                                  "متابعة ←"),
            ("booking.selectPatientFirst", "Please select a patient from the list first.", "يرجى اختيار مريض من القائمة أولاً."),
            ("booking.appointmentSaved",   "Appointment booked.",                         "تم حجز الموعد."),
            ("booking.invoiceSkipped",     "Appointment booked. Invoice can be created later.", "تم حجز الموعد. يمكن إنشاء الفاتورة لاحقاً."),

            // ---------------- Stage 5A: clinic settings ----------------
            ("clinicsettings.title",          "Clinic Settings",                    "إعدادات العيادة"),
            ("clinicsettings.general",        "General Information",                "البيانات العامة"),
            ("clinicsettings.location",       "Location & Google",                  "الموقع وجوجل"),
            ("clinicsettings.prices",         "Prices & Appointments",              "الأسعار والمواعيد"),
            ("clinicsettings.doctor",         "Doctor Profile",                     "الملف التعريفي للطبيب"),
            ("clinicsettings.schedule",       "Working Hours",                      "مواعيد العمل"),
            ("clinicsettings.media",          "Clinic Images",                      "صور العيادة"),
            ("clinicsettings.generalSaved",   "General information saved.",         "تم حفظ البيانات العامة."),
            ("clinicsettings.locationSaved",  "Location saved.",                    "تم حفظ الموقع."),
            ("clinicsettings.pricesSaved",    "Prices saved.",                      "تم حفظ الأسعار."),
            ("clinicsettings.doctorSaved",    "Doctor profile saved.",              "تم حفظ الملف التعريفي للطبيب."),
            ("clinicsettings.logoSaved",      "Logo saved.",                        "تم حفظ الشعار."),
            ("clinicsettings.logoCleared",    "Logo removed.",                      "تم حذف الشعار."),
            ("clinicsettings.doctorPhotoSaved", "Doctor photo saved.",              "تم حفظ صورة الطبيب."),
            ("clinicsettings.doctorPhotoCleared", "Doctor photo removed.",          "تم حذف صورة الطبيب."),
            ("clinicsettings.scheduleSaved",  "Working hours saved.",               "تم حفظ مواعيد العمل."),
            ("clinicsettings.mediaSaved",     "Image saved.",                       "تم حفظ الصورة."),
            ("clinicsettings.mediaDeleted",   "Image deleted.",                     "تم حذف الصورة."),
            ("clinicsettings.noClinic",       "This account is not attached to a clinic, so clinic settings cannot be opened.", "هذا الحساب غير مرتبط بعيادة، لذلك لا يمكن فتح إعدادات العيادة."),
            ("clinicsettings.targetRequired", "Choose the clinic to edit first.",   "اختر العيادة المطلوب تعديلها أولاً."),
            ("clinicsettings.imageRequired",  "Choose an image first.",             "اختر صورة أولاً."),
            ("clinicsettings.imageTooLarge",  "The image is larger than 2 MB.",     "حجم الصورة أكبر من 2 ميجابايت."),
            ("clinicsettings.invalidImage",   "Only real JPG or PNG images are allowed.", "يُسمح فقط بصور JPG أو PNG الحقيقية."),
            ("clinicsettings.imageTypeMismatch", "The image content does not match its file type.", "محتوى الصورة لا يطابق نوع الملف."),
            ("clinicsettings.invalidMediaFileName", "Enter a valid image file name.", "أدخل اسم ملف صورة صالحاً."),
            ("clinicsettings.mediaLimit",     "A clinic can have at most 4 images.", "يمكن أن تحتوي العيادة على 4 صور كحد أقصى."),
            ("clinicsettings.mediaSortOrder", "The display order must be between 1 and 4.", "ترتيب العرض يجب أن يكون بين 1 و4."),
            ("clinicsettings.mediaSortOrderTaken", "Another image already uses this display order.", "توجد صورة أخرى تستخدم ترتيب العرض نفسه."),
            ("clinicsettings.urlHttpsRequired", "The map link must start with https://", "يجب أن يبدأ رابط الخريطة بـ https://"),
            ("clinicsettings.latitudeRange",  "Latitude must be between -90 and 90.", "يجب أن يكون خط العرض بين -90 و90."),
            ("clinicsettings.longitudeRange", "Longitude must be between -180 and 180.", "يجب أن يكون خط الطول بين -180 و180."),
            ("clinicsettings.ratingRange",    "The Google rating must be between 0 and 5.", "تقييم جوجل يجب أن يكون بين 0 و5."),
            ("clinicsettings.reviewCountRange", "The number of reviews cannot be negative.", "عدد المراجعات لا يمكن أن يكون سالباً."),
            ("clinicsettings.priceRange",     "The price must be between 0 and 99,999,999.99.", "يجب أن يكون السعر بين 0 و99,999,999.99."),
            ("clinicsettings.slotRange",      "The appointment slot must be between {0} and {1} minutes.", "مدة الموعد يجب أن تكون بين {0} و{1} دقيقة."),
            ("clinicsettings.scheduleTooMany", "A week can have at most 14 shifts.", "يمكن أن يحتوي الأسبوع على 14 وردية كحد أقصى."),
            ("clinicsettings.scheduleInvalidDay", "The day of the shift is not valid.", "يوم الوردية غير صالح."),
            ("clinicsettings.scheduleInvalidShift", "The shift number must be 1 or 2.", "رقم الوردية يجب أن يكون 1 أو 2."),
            ("clinicsettings.scheduleInvalidTimes", "The closing time must be later than the opening time on the same day.", "يجب أن يكون وقت الإغلاق بعد وقت الفتح في اليوم نفسه."),
            ("clinicsettings.scheduleTooShort", "A shift must last at least 5 minutes.", "يجب أن تستمر الوردية 5 دقائق على الأقل."),
            ("clinicsettings.scheduleDuplicate", "The same day and shift number is entered twice.", "تم إدخال اليوم ورقم الوردية نفسيهما مرتين."),
            ("clinicsettings.scheduleOverlap", "The second shift must start after the first shift ends.", "يجب أن تبدأ الوردية الثانية بعد انتهاء الوردية الأولى."),
            ("clinicsettings.scheduleDefaultHint", "When no shift is entered, the clinic is considered open every day from 08:00 to 21:45.", "عند عدم إدخال ورديات يُعتبر أن العيادة مفتوحة كل يوم من 08:00 إلى 21:45."),
            ("clinicsettings.mediaHint",      "Up to 4 JPG or PNG images, 2 MB each, shown in the order 1 to 4.", "حتى 4 صور JPG أو PNG بحجم 2 ميجابايت لكل صورة، تُعرض بالترتيب من 1 إلى 4."),
            ("clinicsettings.imageHint",      "JPG or PNG, maximum 2 MB.",           "JPG أو PNG بحد أقصى 2 ميجابايت."),

            // ---------------- Stage 5B: settings screen + appointment slots ----------------
            ("settings.personalSaved",        "Personal preferences saved.",        "تم حفظ التفضيلات الشخصية."),
            ("settings.saveCard",             "Save",                               "حفظ"),

            // Clinic information / logo
            ("clinicsettings.addressShort",   "Address",                            "العنوان"),
            ("clinicsettings.addressText",    "Detailed address",                   "العنوان بالتفصيل"),
            ("clinicsettings.logoTitle",      "Clinic logo",                        "شعار العيادة"),
            ("clinicsettings.chooseImage",    "Choose image...",                    "اختيار صورة..."),
            ("clinicsettings.saveLogo",       "Save logo",                          "حفظ الشعار"),
            ("clinicsettings.savePhoto",      "Save photo",                         "حفظ الصورة"),
            ("clinicsettings.removeLogo",     "Remove logo",                        "حذف الشعار"),
            ("clinicsettings.removePhoto",    "Remove photo",                       "حذف الصورة"),
            ("clinicsettings.noLogo",         "No logo uploaded yet.",              "لم يتم رفع شعار بعد."),
            ("clinicsettings.noPhoto",        "No photo uploaded yet.",             "لم يتم رفع صورة بعد."),
            ("clinicsettings.logoCardHint",   "Shown on invoices, prescriptions and the public page. JPG or PNG, maximum 2 MB.", "يظهر على الفواتير والروشتات والصفحة العامة. JPG أو PNG بحد أقصى 2 ميجابايت."),
            ("clinicsettings.photoCardHint",  "Shown on the public clinic page. JPG or PNG, maximum 2 MB.", "تظهر في الصفحة العامة للعيادة. JPG أو PNG بحد أقصى 2 ميجابايت."),
            ("clinicsettings.removeLogoConfirm", "Remove the clinic logo?",         "حذف شعار العيادة؟"),
            ("clinicsettings.removePhotoConfirm", "Remove the doctor photo?",       "حذف صورة الطبيب؟"),
            ("clinicsettings.imageSelected",  "Image selected. Press Save to store it.", "تم اختيار الصورة. اضغط حفظ لتخزينها."),
            ("clinicsettings.logoPending",    "The logo is not saved yet.",         "لم يتم حفظ الشعار بعد."),
            ("clinicsettings.photoPending",   "The photo is not saved yet.",        "لم يتم حفظ الصورة بعد."),

            // Working schedule
            ("clinicsettings.dayOff",         "Day off",                            "يوم إجازة"),
            ("clinicsettings.shift1",         "Shift 1",                            "الوردية الأولى"),
            ("clinicsettings.shift2",         "Shift 2",                            "الوردية الثانية"),
            ("clinicsettings.secondShift",    "Second shift",                       "وردية ثانية"),
            ("clinicsettings.scheduleCardHint", "Uncheck Day off and set the shift times. Leave the second shift off when the clinic works one shift.", "أزل علامة يوم الإجازة واضبط أوقات الوردية. اترك الوردية الثانية مغلقة إذا كانت العيادة تعمل بوردية واحدة."),
            ("clinicsettings.scheduleAllOff", "All seven days are days off. The clinic will not accept any appointment; check at least one working day.", "كل أيام الأسبوع إجازة. لن تقبل العيادة أي موعد؛ اختر يوماً واحداً على الأقل."),
            ("day.sunday",                    "Sunday",                             "الأحد"),
            ("day.monday",                    "Monday",                             "الاثنين"),
            ("day.tuesday",                   "Tuesday",                            "الثلاثاء"),
            ("day.wednesday",                 "Wednesday",                          "الأربعاء"),
            ("day.thursday",                  "Thursday",                           "الخميس"),
            ("day.friday",                    "Friday",                             "الجمعة"),
            ("day.saturday",                  "Saturday",                           "السبت"),

            // Slot duration
            ("clinicsettings.slotTitle",      "Appointment duration",               "مدة الموعد"),
            ("clinicsettings.slotMinutes",    "Slot length (minutes)",              "مدة الموعد (بالدقائق)"),
            ("clinicsettings.slotCardHint",   "The booking screen builds its time list from this length. Between 5 and 120 minutes.", "شاشة الحجز تبني قائمة الأوقات من هذه المدة. بين 5 و120 دقيقة."),

            // Doctor profile
            ("clinicsettings.specialty",      "Specialty",                          "التخصص"),
            ("clinicsettings.bio",            "About the doctor",                   "نبذة عن الطبيب"),
            ("clinicsettings.experience",     "Experience",                         "الخبرات"),
            ("clinicsettings.doctorCardHint", "These texts appear on the public clinic page (coming later).", "تظهر هذه النصوص في الصفحة العامة للعيادة (قريباً)."),

            // Website images
            ("clinicsettings.mediaTitle",     "Website images",                     "صور الموقع"),
            ("clinicsettings.mediaSlot",      "Image {0}",                          "صورة {0}"),
            ("clinicsettings.mediaEmpty",     "Empty slot",                         "خانة فارغة"),
            ("clinicsettings.mediaChoose",    "Choose",                             "اختيار"),
            ("clinicsettings.mediaReplace",   "Replace",                            "استبدال"),
            ("clinicsettings.mediaRemove",    "Remove",                             "إزالة"),
            ("clinicsettings.mediaRemoveConfirm", "Remove this image?",             "حذف هذه الصورة؟"),
            ("clinicsettings.mediaCardHint",  "Up to 4 images for the website, shown in order 1 to 4. Separate from the logo. JPG or PNG, maximum 2 MB.", "حتى 4 صور للموقع تُعرض بالترتيب من 1 إلى 4. منفصلة عن الشعار. JPG أو PNG بحد أقصى 2 ميجابايت."),

            // Location
            ("clinicsettings.mapsUrl",        "Google Maps link",                   "رابط خرائط جوجل"),
            ("clinicsettings.latitude",       "Latitude",                           "خط العرض"),
            ("clinicsettings.longitude",      "Longitude",                          "خط الطول"),
            ("clinicsettings.placeId",        "Google Place ID",                    "معرف المكان في جوجل"),
            ("clinicsettings.locationCardHint", "Optional. The detailed address and the map data are shown on the public page.", "اختياري. العنوان بالتفصيل وبيانات الخريطة تظهر في الصفحة العامة."),

            // Prices
            ("clinicsettings.examPrice",      "Examination price",                  "سعر الكشف"),
            ("clinicsettings.followUpPrice",  "Follow-up price",                    "سعر المتابعة"),
            ("clinicsettings.pricesCardHint", "Used as the default amount of a new invoice; it can still be changed there. Leave 0 for no default.", "تُستخدم كمبلغ افتراضي للفاتورة الجديدة، ويمكن تغييرها هناك. اترك 0 لعدم وجود قيمة افتراضية."),

            // Google rating
            ("clinicsettings.googleTitle",    "Google rating",                      "تقييم جوجل"),
            ("clinicsettings.ratingStored",   "Stored rating",                      "التقييم المحفوظ"),
            ("clinicsettings.reviewCountStored", "Stored reviews",                  "المراجعات المحفوظة"),
            ("clinicsettings.lastSync",       "Last sync",                          "آخر مزامنة"),
            ("clinicsettings.neverSynced",    "Never synced",                       "لم تتم المزامنة بعد"),
            ("clinicsettings.autoSyncNote",   "Automatic Google sync will be added later. Until then, enter the values manually; they are stored as temporary values.", "ستتم إضافة المزامنة التلقائية مع جوجل لاحقاً. حتى ذلك الحين أدخل القيم يدوياً؛ تُحفظ كقيم مؤقتة."),
            ("clinicsettings.manualRating",   "Manual rating (0 - 5)",              "تقييم يدوي (0 - 5)"),
            ("clinicsettings.manualReviewCount", "Manual number of reviews",        "عدد المراجعات اليدوي"),
            ("clinicsettings.googleSaved",    "Google rating saved.",               "تم حفظ تقييم جوجل."),
            ("clinicsettings.googleNone",     "Not set",                            "غير محدد"),

            // Appointment slots (SlotService)
            ("slots.status.free",             "Free",                               "متاح"),
            ("slots.status.booked",           "Booked",                             "محجوز"),
            ("slots.status.past",             "Past",                               "انتهى"),
            ("slots.status.dayOff",           "Day off",                            "إجازة"),
            ("slots.bookedWith",              "Booked - {0}",                       "محجوز - {0}"),
            ("slots.dayOffHint",              "The clinic is closed on this day. Pick another day.", "العيادة مغلقة في هذا اليوم. اختر يوماً آخر."),
            ("slots.noFreeSlot",              "There is no free time on this day. Pick another day.", "لا يوجد وقت متاح في هذا اليوم. اختر يوماً آخر."),
            ("slots.selectFreeOnly",          "Only free times can be selected.",   "يمكن اختيار الأوقات المتاحة فقط."),
            ("slots.reasonDayOff",            "The selected day is a day off, so the nearest day with a free time was selected.", "اليوم المحدد إجازة، لذلك تم اختيار أقرب يوم به وقت متاح."),
            ("slots.reasonPast",              "The working day is over, so the nearest day with a free time was selected.", "انتهى يوم العمل، لذلك تم اختيار أقرب يوم به وقت متاح."),
            ("slots.reasonFull",              "All times of the selected day are booked, so the nearest day with a free time was selected.", "كل أوقات اليوم المحدد محجوزة، لذلك تم اختيار أقرب يوم به وقت متاح."),
            ("slots.suggestedDay",            "Selected day: {0}",                  "اليوم المختار: {0}"),
            ("slots.noSuggestion",            "No free time was found in the next days. Pick another day manually.", "لم يتم العثور على وقت متاح في الأيام القادمة. اختر يوماً آخر يدوياً."),
            ("slots.daySummary",              "{0} free of {1} times",              "{0} متاح من {1} وقت"),
            ("slots.timeRequired",            "Choose a free time first.",          "اختر وقتاً متاحاً أولاً."),
            ("slots.loading",                 "Loading the available times...",     "جارٍ تحميل الأوقات المتاحة..."),

            // Stage 5B - queue date of a linked appointment + files in the patient dialog
            ("billing.queueFromAppointment",  "Queue date follows the appointment date: {0}", "تاريخ الدور يتبع تاريخ الموعد: {0}"),
            ("patients.filesSection",         "Patient files",                      "ملفات المريض"),
            ("patients.filesNewHint",         "The selected files are saved after the patient is saved.", "تُحفظ الملفات المختارة بعد حفظ المريض."),
            ("files.addFile",                 "Add File",                           "إضافة ملف"),
            ("files.pendingCount",            "Files waiting for the patient to be saved: {0}", "ملفات في انتظار حفظ المريض: {0}"),
            ("files.pendingListHint",         "The files below will be uploaded when the patient is saved.", "ستُرفع الملفات التالية عند حفظ المريض."),
            ("files.pendingSaved",            "Files saved: {0}",                   "تم حفظ الملفات: {0}"),
            ("files.pendingPartial",          "Some files could not be saved. Still pending: {0}. {1}", "تعذّر حفظ بعض الملفات. ما زال في الانتظار: {0}. {1}"),
            ("files.removePendingConfirm",    "Remove the file '{0}' from the pending list?", "هل تريد إزالة الملف '{0}' من قائمة الانتظار؟"),

            // Patients screen - infinite scroll (fixed total count + subtle loading text)
            ("patients.totalCount",           "{0} patients",                       "{0} مريض"),
            ("patients.loadingMore",          "Loading more...",                    "جارٍ التحميل...")
        };
    }

    /// <summary>
    /// Short alias used everywhere in the UI: L.T("key"), L.SetLanguage("en"), L.ApplyRtl(control).
    /// </summary>
    public static class L
    {
        public static string T(string key) => Localization.T(key);

        public static string T(string key, params object?[] args) => Localization.T(key, args);

        public static string CurrentLanguage => Localization.CurrentLanguage;

        public static bool IsRtl => Localization.IsRightToLeft;

        public static string GetString(string key, string language) => Localization.GetString(key, language);

        /// <summary>Switches the language for the running application (persisted in appsettings.json).</summary>
        public static void SetLanguage(string language) => Localization.SetLanguageAndSave(language);

        public static event EventHandler? LanguageChanged
        {
            add => Localization.LanguageChanged += value;
            remove => Localization.LanguageChanged -= value;
        }

        public static void ApplyRtl(Control? control) => Localization.ApplyRtl(control);
    }
}
