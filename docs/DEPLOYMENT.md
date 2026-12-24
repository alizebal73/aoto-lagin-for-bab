# راهنمای استقرار آزمایشی GameNet Accounts

این راهنما برای یک کیس مدیر و یک کیس مشتری آزمایشی است. تا پایان پذیرش، از رمز اکانت‌های اصلی استفاده نکن.

## پیش‌نیازها

- PostgreSQL روی کیس مدیر
- خروجی self-contained ساخته‌شده با .NET 10 SDK
- IP خصوصی ثابت برای کیس مدیر؛ نمونه پیش‌فرض 192.168.0.9
- ارتباط LAN بین مدیر و مشتری

این برنامه دیتابیس مستقل خودش را می‌خواهد؛ از دیتابیس GameNet 5 استفاده نکن.

## ۱. ساخت خروجی

روی سیستم ساخت از ریشه مخزن:

```powershell
.\scripts\publish.ps1
```

این فرمان Restore، Build، Test و Publish را اجرا می‌کند. اولین Restore به NuGet نیاز دارد؛ بعد از Publish، اجرای عادی برنامه‌ها به نصب جداگانه .NET Runtime نیاز ندارد.

خروجی:
- `artifacts/publish/Server`
- `artifacts/publish/Admin`
- `artifacts/publish/Client`
- `artifacts/publish/LauncherInspector`
- `artifacts/publish/LauncherInspector`

## ۲. تنظیم دیتابیس

در PostgreSQL یک database و role اختصاصی بساز؛ مثلاً `gamenet_accounts`.

PowerShell را با Administrator اجرا و دستور زیر را اجرا کن:

```powershell
.\scripts\set-database-connection.ps1
```

Connection String در ورودی مخفی دریافت و با DPAPI LocalMachine ذخیره می‌شود. فایل در `C:\ProgramData\GameNet\Secrets\postgres.connection.dpapi` قرار می‌گیرد و ACL آن به SYSTEM و Administrators محدود است.

## ۳. نصب Server و Admin

روی کیس مدیر:

```powershell
.\scripts\install.ps1 -Role Server -PublishDirectory .\artifacts\publish\Server
.\scripts\install.ps1 -Role Admin -PublishDirectory .\artifacts\publish\Admin
```

Server به‌عنوان Windows Service واقعی با حساب LocalSystem و Startup خودکار نصب می‌شود. Recovery action آن نیز پس از خطا، سرویس را Restart می‌کند.

## ۴. فعال‌سازی TLS LAN

روی کیس مدیر با Administrator:

```powershell
.\scripts\setup-lan-certificate.ps1
```

اسکریپت یک گواهی داخلی با نام `gamenet.local` و SAN شامل IP سرور می‌سازد، آن را در LocalMachine نصب می‌کند، private key را non-exportable نگه می‌دارد و Read را فقط به SYSTEM می‌دهد. همچنین firewall ورودی TCP 5081 را برای LocalSubnet باز می‌کند.

پس از این تنظیم:
- پنل مدیر: `http://127.0.0.1:5080`
- کلاینت‌ها: `https://192.168.0.9:5081` (IP را با شبکه واقعی خودت جایگزین کن)

بدون مقدار pin معتبر، سرور فقط روی loopback فعال می‌شود.

ابتدا روی کیس مدیر این دو نشانی را بررسی کن:
- `http://127.0.0.1:5080/health/live`
- `http://127.0.0.1:5080/health/ready`

هر دو باید موفق باشند.

## ۵. آماده‌سازی کلاینت

فایل عمومی `C:\ProgramData\GameNet\Certificates\GameNetServer.cer` را به کیس مشتری منتقل کن. Private Key را منتقل نکن.

روی کیس مشتری با Administrator:

```powershell
.\scripts\trust-server-certificate.ps1 -CertificatePath .\GameNetServer.cer
```

مقدار SHA-256 که اسکریپت گواهی سرور چاپ کرد را بردار و در فایل `appsettings.json` خروجی Client قرار بده:

- `Server.BaseUrl` = `https://192.168.0.9:5081`
- `Server.CertificateSha256` = مقدار SHA-256 گواهی

سپس کلاینت را نصب کن:

```powershell
.\scripts\install.ps1 -Role Client -PublishDirectory .\artifacts\publish\Client
```

## ۶. ثبت کیس و تخصیص

۱. پنل Manager را باز کن و گاوصندوق را با رمز اصلی قوی راه‌اندازی کن.
۲. در «کامپیوترها و کیس‌ها» یک PC با کد ثابت مثل PC-01 بساز.
۳. کد Enrollment یک‌بارمصرف را روی همان کیس در پنجره ثبت کلاینت وارد کن.
۴. حساب آزمایشی بساز و آن را به کیس و سرویس مربوط تخصیص بده.
۵. در «تنظیمات لانچرها» مسیر EXE و SHA-256 گواهی ناشر را ثبت کن؛ مسیر باید در همان محل روی کیس مشتری موجود باشد.
۶. از کلاینت اجرا را آزمایش کن. کلاینت قبل از اجرا تخصیص را دوباره از سرور می‌پرسد و امضای Authenticode را با WinVerifyTrust cache-only بررسی می‌کند.

در این مرحله هنوز username/password به لانچر وارد نمی‌شود.

## ۷. بررسی Kiosk کیس مشتری

پیش از استقرار بدون نظارت، روی هر کیس مشتری اجرا کن: inspect-kiosk-readiness.ps1 -OutputPath kiosk-readiness.json. این اسکریپت فقط Edition/Build و featureهای Kiosk را گزارش می‌دهد. روی Windows Pro باید Assigned Access restricted user experience را ارزیابی کنی؛ Shell Launcher برای Pro نیست. هیچ Policy را از طریق این اسکریپت تغییر نده.

## ۸. پشتیبان‌گیری

از منوی «پشتیبان‌گیری و بازیابی» یک فایل `.gnbackup` با رمز مستقل حداقل ۱۶ نویسه بساز. رمز پشتیبان را جدا از فایل نگهداری کن.

Restore فقط روی دیتابیس خالی یا دیتابیسی که فقط Vault اولیه دارد امکان‌پذیر است. پس از بازیابی، نشست فعلی قفل می‌شود و ورود مجدد با رمز اصلی Vault داخل backup لازم است.

## ۸. حذف برنامه

برای حذف یک جزء یا همه اجزا:

```powershell
.\scripts\uninstall.ps1 -Role Client
.\scripts\uninstall.ps1 -Role Admin
.\scripts\uninstall.ps1 -Role Server
```

`-Role All` هر سه را حذف می‌کند. دیتابیس PostgreSQL، رمز DPAPI، Vault، گواهی‌ها و backupها حذف نمی‌شوند.

## محدودیت‌های نسخه آزمایشی

- ورود خودکار به فرم‌های Steam/Epic/Zula هنوز فعال نیست.
- Steam Guard هنوز باید از مسیر مدیر و به‌صورت دستی تکمیل شود.
- MFA ایمیلی خودکار با حالت کاملاً آفلاین سازگار نیست.
- WPF به‌تنهایی Kiosk نیست؛ روی کیس مشتری بدون سیاست OS-level و آزمون Kiosk مستقر نکن.
- سرویس با نام GameNetAccountsServer نصب می‌شود و در حذف برنامه، دیتابیس و اسرار باقی می‌مانند.
- Restore، TLS و نصب باید ابتدا روی سیستم آزمایشی واقعی تمرین شوند.
