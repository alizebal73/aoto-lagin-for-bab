# GameNet Accounts

سامانه مدیریت مرکزی حساب‌های گیم‌نت با یک برنامه مدیر، یک سرور محلی و کلاینت‌های محدود روی کامپیوترهای مشتری.

## وضعیت فعلی

**نسخه توسعه‌ای 0.1 — زیرساخت اولیه**

در این مرحله موارد زیر ایجاد شده‌اند:

- Solution دات‌نت و کتابخانه قراردادهای مشترک
- کاتالوگ اولیه Steam، Epic Games، Zula، Gmail، Outlook و Yahoo Mail
- اعتبارسنجی اولیه فراداده حساب و الزام انتخاب صندوق بازیابی برای MFA ایمیلی
- پروژه ASP.NET Core Server با health endpoint و کاتالوگ سرویس‌ها
- مدل اولیه PostgreSQL برای حساب، دستگاه و تخصیص
- پوسته WPF برنامه مدیر و کلاینت
- تست‌های واحد کاتالوگ و قواعد اعتبارسنجی

هنوز **مدیریت واقعی رمزها، ورود مدیر، ثبت دستگاه، تخصیص، تحویل رمز، ورود خودکار لانچر و MFA** پیاده‌سازی نشده‌اند. تا زمان تکمیل احراز هویت و گاوصندوق رمزگذاری‌شده، هیچ endpoint برای دریافت یا تحویل رمز وجود ندارد.

## فناوری

- .NET 10 LTS / C#
- WPF برای برنامه مدیر و کلاینت
- ASP.NET Core برای سرور
- PostgreSQL و EF Core / Npgsql
- تست واحد با xUnit

## ساخت در ویندوز

پیش‌نیازها:
- .NET 10 SDK
- Visual Studio 2022 با workload مربوط به .NET Desktop Development، یا ابزار خط فرمان
- PostgreSQL 17 یا جدیدتر برای مرحله اتصال دیتابیس

از ریشه مخزن:

```powershell
dotnet restore .\GameNet.Accounts.sln
dotnet build .\GameNet.Accounts.sln -c Release
dotnet test .\GameNet.Accounts.sln -c Release
```

برای اجرای سرور:

```powershell
dotnet run --project .\src\GameNet.Accounts.Server\GameNet.Accounts.Server.csproj
```

سرور در تنظیم پیش‌فرض فقط روی `127.0.0.1:5080` گوش می‌دهد. این عمداً محلی است؛ تا زمانی که TLS، احراز هویت دستگاه و firewall آماده نشده‌اند، API را روی LAN منتشر نکن.

نشانی‌های آزمایشی:
- `GET http://127.0.0.1:5080/health/live`
- `GET http://127.0.0.1:5080/health/ready`
- `GET http://127.0.0.1:5080/api/v1/catalog/services`

برای health readiness دیتابیس، مقدار `ConnectionStrings:GameNet` را در تنظیمات محلی خارج از Git یا متغیر محیطی `ConnectionStrings__GameNet` تنظیم کن. رمز دیتابیس را وارد فایل تنظیمات commit‌شده نکن.

## اجرای رابط‌ها

```powershell
dotnet run --project .\src\GameNet.Accounts.Admin\GameNet.Accounts.Admin.csproj
dotnet run --project .\src\GameNet.Accounts.Client\GameNet.Accounts.Client.csproj
```

برنامه مدیر به سرور محلی روی loopback وصل می‌شود. کلاینت، آدرس سرور را از فایل محلی `appsettings.json` می‌خواند؛ پیش‌فرض آن `https://192.168.0.9:5081` است. این endpoint هنوز روی سرور فعال نشده است و تا زمان نصب گواهی TLS و فعال‌سازی احراز هویت دستگاه، کلاینت به سرور متصل نخواهد شد. کلاینت فقط loopback یا نشانی خصوصی LAN با HTTPS و نام‌های داخلی `.local` و `.lan` را می‌پذیرد.

در این مرحله هر دو رابط صرفاً پوسته اولیه‌اند. کلاینت تا زمان enrollment و تخصیص از سوی مدیر، گزینه‌های بازی را غیرفعال نگه می‌دارد.

## مرز شبکه

- سرویس مدیریت در تنظیم فعلی فقط به loopback متصل است.
- هیچ telemetry، cloud sync یا تماس با API شخص ثالث در کد اولیه وجود ندارد.
- Steam، Epic و خود بازی‌ها در صورت نیاز خودشان به اینترنت متصل می‌شوند؛ این از اتصال شبکه‌ای سامانه مدیریت جداست.
- خواندن خودکار کد ایمیل در نسخه پایه فعال نیست. این قابلیت به اتصال بیرونی از طرف سرور و مجوز رسمی صندوق ایمیل نیاز دارد؛ در نسخه پایه کد MFA از طریق مدیر تأیید می‌شود.

## مستندات

- [دامنه محصول](docs/PRODUCT-SCOPE.md)
- [معماری](docs/ARCHITECTURE.md)
- [خط مبنای امنیت](docs/SECURITY-BASELINE.md)
- [نقشه راه](docs/ROADMAP.md)
- [وضعیت پیاده‌سازی](docs/IMPLEMENTATION-STATUS.md)

اطلاعات واقعی حساب‌ها، کلیدها، گواهی‌ها، دیتابیس و نسخه‌های پشتیبان نباید وارد GitHub شوند.
