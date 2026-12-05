\# Clinic Management System | نظام إدارة العيادات



Internal desktop clinic management system built with \*\*C# (.NET)\*\* and \*\*Microsoft SQL Server\*\*.



نظام سطح مكتب داخلي لإدارة العيادات الطبية، مبني باستخدام \*\*C# (.NET)\*\* و \*\*Microsoft SQL Server\*\*.



\---



\## Key Features | المميزات الأساسية



\- \*\*Multi-Clinic Support | دعم تعدد العيادات:\*\*  

&#x20; Full data isolation per clinic using `ClinicID`.  

&#x20; عزل كامل لبيانات كل عيادة باستخدام `ClinicID`.



\- \*\*Clinic \& Doctor Management | إدارة بيانات العيادة والطبيب:\*\*  

&#x20; Configure clinic profile, logo, doctor details, consultation/follow-up fees, gallery photos, and working hours.  

&#x20; التحكم في بيانات العيادة، الشعار، ملف الطبيب، أسعار الكشف والمتابعة، معرض الصور، وساعات العمل.



\- \*\*Appointment Scheduling | جدولة وتنظيم المواعيد:\*\*  

&#x20; Flexible shift management (single or morning/evening shifts) with custom slot durations and conflict prevention.  

&#x20; إدارة مرنة لفترات العمل (فترة واحدة أو فترتين صباحية ومسائية) مع تحديد مدة الكشف ومنع تعارض المواعيد.



\- \*\*Billing \& Queue Management | الفواتير وطابور الانتظار:\*\*  

&#x20; Manage patient appointments, invoices, and daily clinic workflow.  

&#x20; إدارة حجوزات المرضى، الفواتير، وسير العمل اليومي داخل العيادة.



\---



\## Project Structure | هيكل المشروع



\- `UI/` — Desktop user interface forms and views | واجهات المستخدم ونماذج الشاشات

\- `BLL/` — Business Logic Layer | طبقة منطق الأعمال والقواعد

\- `DAL/` — Data Access Layer | طبقة التعامل مع قاعدة البيانات

\- `Models/` — Data entities and models | الكيانات ونماذج البيانات

\- `Helpers/` — Utility and configuration helpers | الأدوات المساعدة والإعدادات

\- `Database/` — Sequential SQL Server setup and migration scripts | ملفات إنشاء وتحديث قاعدة البيانات



\---



## How to Run Locally | طريقة التشغيل على الجهاز

1. **Database Setup | إعداد قاعدة البيانات:**

Open **SQL Server Management Studio (SSMS)** and execute the scripts inside the `Database/` folder in numerical order (`01_CreateDatabase.sql` through `06_InvoiceQueueFromAppointment.sql`).

افتح برنامج **SQL Server Management Studio (SSMS)** ونفّذ ملفات السكربت الموجودة داخل مجلد `Database/` بالترتيب الرقمي من `01_CreateDatabase.sql` حتى `06_InvoiceQueueFromAppointment.sql`.

2. **Run via Terminal / IDE | التشغيل عبر الطرفية أو المحرر:**

Open a terminal (PowerShell, CMD, or VS Code Terminal) inside the project folder containing `ClinicManagement.csproj` and run `dotnet run --project ClinicManagement.csproj` (you can also use a compatible IDE such as VS Code or a modern Visual Studio version).

افتح التيرمنال (PowerShell أو CMD أو تيرمنال VS Code) داخل مجلد المشروع الذي يحتوي على ملف `ClinicManagement.csproj` ونفّذ الأمر `dotnet run --project ClinicManagement.csproj` (ويمكنك أيضاً استخدام محرر متوافق مثل VS Code أو إصدار حديث من Visual Studio).

3. **First-Run Connection Setup | إعداد الاتصال عند التشغيل الأول:**

On first launch, the **First Run — Database Connection** window opens automatically—enter your SQL Server name, click **Test Connection**, and click **Save** (manual editing of `appsettings.json` is not required for standard setup).

عند التشغيل الأول ستفتح نافذة **التشغيل الأول — الاتصال بقاعدة البيانات** تلقائياً؛ أدخل اسم السيرفر الخاص بك، ثم اضغط **اختبار الاتصال** وبعدها **حفظ** (ولا حاجة لتعديل ملف `appsettings.json` يدوياً في الإعداد العادي).

