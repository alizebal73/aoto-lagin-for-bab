# راهنمای استقرار آزمایشی GameNet Accounts

این راهنما برای یک کیس مدیر و یک یا دو کیس مشتری است. تا پایان پذیرش آزمایشی، رمزهای حیاتی و حساب‌های اصلی را وارد نکن.

## پیش‌نیازها

- ویندوز ۱۰/۱۱ پشتیبانی‌شده روی کیس مدیر و مشتری
- PostgreSQL نصب‌شده روی کیس مدیر
- .NET 10 SDK فقط روی سیستم ساخت
- اتصال LAN ثابت بین کیس مدیر و مشتری
- IP ثابت کیس مدیر؛ مقدار پیش‌فرض فعلی در تنظیمات نمونه `192.168.0.9`
- دسترسی Administrator فقط برای نصب و تنظیم Firewall/Certificate

این برنامه دیتابیس مستقل خودش را می‌خواهد. از دیتابیس GameNet 5 یا جدول‌های آن استفاده نکن.

## ۱. ساخت خروجی

روی سیستم توسعه که .NET 10 SDK دارد، از ریشه مخزن:

```powershell
.\scripts\publish.ps1
```

این مرحله NuGet Restore، Build، Test و انتشار self-contained را انجام می‌دهد. اولین Restore به دسترسی مخازن NuGet نیاز دارد؛ پس از ساخت، برنامه‌های خروجی برای اجرای عادی به نصب .NET Runtime یا Cloud نیاز ندارند.

خروجی‌ها:
- `artifacts/publish/Server`
- `artifacts/publish/Admin`
- `artifacts/publish/Client`
- `artifacts/publish/LauncherInspector`

## ۲. ساخت دیتابیس مستقل PostgreSQL

در PostgreSQL روی کیس مدیر یک role و database جدید بساز؛ نام نمونه:

- Database: `gamenet_accounts`
- Role: `gamenet_accounts`

یک رمز قوی و اختصاصی برای این role تعیین کن. این رمز را با رمز اصلی گاوصندوق یکسان انتخاب نکن.

Connection String نمونه برای نصب محلی:

```text
Host=127.0.0.1;Port=5432;Database=gamenet_accounts;Username=gamenet_accounts;Password=YOUR_DATABASE_PASSWORD
```

PowerShell را با Administrator باز کن و اجرا کن:

```powershell
.\scripts\set-database-connection.ps1
```

Connection String در ورودی مخفی وارد می‌شود و با DPAPI LocalMachine در `C:\ProgramData\GameNet\Secrets` ذخیره می‌شود. نصب‌کننده Server اگر این فایل وجود نداشته باشد متوقف می‌شود.

## ۳. نصب Server و Admin روی کیس مدیر

فایل‌های انتشار را به کیس مدیر منتقل کن. از PowerShell با Administrator:

```powershell
.\scripts\install.ps1 -Role Server -PublishDirectory .\artifacts\publish\Server
.\scripts\install.ps1 -Role Admin -PublishDirectory .\artifacts\publish\Admin
```

Server از طریق Task Scheduler با حساب SYSTEM در زمان بوت اجرا می‌شود. این نسخه هنوز Windows Service واقعی نیست.

## ۴. گواهی TLS داخلی

روی کیس مدیر گواهی LAN بساز:

```powershell
.\scripts\setup-lan-certificate.ps1
```

IP سرور و پورت LAN باید با شبکه واقعی هماهنگ باشند. اسکریپت گواهی را در LocalMachine نصب می‌کند، کلید خصوصی را non-exportable نگه می‌دارد، دسترسی Read را برای SYSTEM می‌گذارد و Firewall ورودی LAN را تنظیم می‌کند.

پس از اجرای اسکریپت، سرور task را restart می‌کند. ابتدا روی کیس مدیر بررسی کن:

- `http://127.0.0.1:5080/health/live`
- `http://127.0.0.1:5080/health/ready`

هر دو باید موفق باشند. اگر ready پاسخ 503 داد، سرویس PostgreSQL، Connection String یا migration را بررسی کن.

## ۵. آماده‌سازی یک کیس مشتری آزمایشی

فایل عمومی گواهی سرور را با روشی امن از کیس مدیر به کیس آزمایشی منتقل کن. فقط فایل public certificate را منتقل کن؛ private key هرگز از سرور خارج نشود.

روی کیس مشتری با Administrator، گواهی عمومی را به Trusted Root اضافه کن:

```powershell
.\scripts\trust-server-certificate.ps1
```

سپس فایل `appsettings.json` کلاینت را طوری تنظیم کن که:
- Base URL به آدرس LAN سرور با HTTPS و پورت 5081 اشاره کند.
- SHA-256 pin گواهی دقیقاً با مقدار اعلام‌شده توسط اسکریپت سرور یکسان باشد.

کلاینت با pin خالی یا نامعتبر fail-closed متوقف می‌شود.

کلاینت را نصب کن:

```powershell
.\scripts\install.ps1 -Role Client -PublishDirectory .\artifacts\publish\Client
```

## ۶. ثبت کیس و تخصیص حساب

۱. از Start Menu پنل Manager را باز کن.

۲. بار اول یک رمز اصلی قوی برای گاوصندوق ایجاد کن و آن را در جای امن خارج از کامپیوتر نگه دار.

۳. در بخش کامپیوترها، یک کیس با کد ثابت مثلاً `PC-01` بساز و کد Enrollment یک‌بارمصرف دریافت کن.

۴. روی کلاینت، Enrollment را با همان کد انجام بده. کد بعد از استفاده باید باطل شود.

۵. در بخش اکانت‌ها یک حساب آزمایشی Steam یا Epic بساز؛ رمز واقعی را فعلاً وارد نکن.

۶. در بخش تخصیص، حساب را به ترکیب همان کیس و سرویس تخصیص بده.

۷. در تنظیمات لانچر، مسیر EXE محلی و SHA-256 گواهی ناشر را ثبت کن. مسیر باید روی کیس‌های مشتری که از آن profile استفاده می‌کنند یکسان باشد.

۸. از کلاینت بررسی کن فقط سرویس تخصیص‌یافته نمایش داده شود و لانچر رسمی بعد از بررسی امضا اجرا شود.

## ۷. پشتیبان‌گیری

در پنل مدیر بخش پشتیبان‌گیری را باز کن و یک رمز مستقل حداقل ۱۶ نویسه‌ای قرار بده. فایل `.gnbackup` را در دو رسانه جدا نگهداری کن و یک بار Restore را روی دیتابیس آزمایشی خالی انجام بده.

گواهی TLS و private key در backup قرار نمی‌گیرند؛ بعد از نصب مجدد باید گواهی LAN جدید بسازی و pin کلاینت‌ها را به‌روزرسانی کنی.

## محدودیت‌های نسخه آزمایشی فعلی

- کلاینت لانچر رسمی را باز می‌کند، اما username/password را خودکار وارد نمی‌کند.
- تشخیص صفحه ورود و Steam Guard باید با ابزار LauncherInspector روی نسخه واقعی لانچر آزمایش شود.
- MFA ایمیلی خودکار با الزام آفلاین سازگار نیست؛ در نسخه آفلاین کد باید توسط مدیر دستی تأیید شود.
- کلاینت WPF به‌تنهایی Kiosk ویندوزی نیست. تا تکمیل سیاست OS-level آن را روی کیس مشتری بدون نظارت مستقر نکن.
- Restore و install باید روی یک کیس آزمایشی، نه سیستم عملیاتی، ابتدا تمرین شوند.
