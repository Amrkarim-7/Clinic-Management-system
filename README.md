# Clinic Management System

Internal clinic management desktop system built with C# and SQL Server.

## Database Scripts

Run scripts inside Database folder in order from 01\_CreateDatabase.sql to 06\_InvoiceQueueFromAppointment.sql.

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



\## How to Run Locally | طريقة التشغيل على الجهاز



1\. \*\*Database Setup | إعداد قاعدة البيانات:\*\*  

&#x20;  Open \*\*SQL Server Management Studio (SSMS)\*\* and execute the scripts inside the `Database/` folder in numerical order (`01\_CreateDatabase.sql` through `06\_InvoiceQueueFromAppointment.sql`).  

&#x20;  افتح برنامج \*\*SQL Server Management Studio (SSMS)\*\* ونفّذ ملفات السكربت الموجودة داخل مجلد `Database/` بالترتيب الرقمي من `01\_CreateDatabase.sql` حتى `06\_InvoiceQueueFromAppointment.sql`.



2\. \*\*Open Solution | فتح المشروع:\*\*  

&#x20;  Open `ClinicManagement.sln` in \*\*Visual Studio\*\*.  

&#x20;  افتح ملف `ClinicManagement.sln` باستخدام \*\*Visual Studio\*\*.



3\. \*\*Connection Settings | إعدادات الاتصال:\*\*  

&#x20;  Configure your local SQL Server connection in `appsettings.json` if needed.  

&#x20;  تأكد من ضبط إعدادات الاتصال بالسيرفر المحلي داخل ملف `appsettings.json` إذا لزم الأمر.



4\. \*\*Build \& Run | التشغيل:\*\*  

&#x20;  Build and run the project from Visual Studio.  

&#x20;  قم ببناء وتشغيل المشروع من داخل Visual Studio.

