# GameNet Accounts

سامانه محلی مدیریت اکانت‌های گیم‌نت با یک پنل مدیر، سرور PostgreSQL و کلاینت‌های نصب‌شده روی کیس‌های مشتری.

**وضعیت: نسخه توسعه‌ای؛ هنوز برای اکانت‌های اصلی و استفاده بدون نظارت تأیید نهایی نشده است.**

## امکانات پیاده‌سازی‌شده

- گاوصندوق با Argon2id و AES-256-GCM، تغییر رمز اصلی، نشست مدیریتی موقت و قفل خودکار
- پنل WPF برای مدیریت اکانت‌ها، ایمیل بازیابی، کیس‌ها و تخصیص اکانت به کیس/سرویس
- کد Enrollment یک‌بارمصرف با اعتبار ۳۰ دقیقه
- هویت کلاینت با ECDSA P-256؛ کلید خصوصی با DPAPI CurrentUser محافظت می‌شود
- احراز درخواست کلاینت با امضای ECDSA، timestamp و nonce ضدتکرار
- TLS واقعی LAN: پنل مدیر روی loopback و کلاینت‌ها روی HTTPS آدرس خصوصی سرور
- certificate pinning در کلاینت؛ بدون گواهی معتبر سرور فقط loopback فعال می‌ماند
- پروفایل مرکزی لانچر با مسیر EXE و اثرانگشت SHA-256 گواهی ناشر
- اجرای لانچر رسمی فقط پس از WinVerifyTrust cache-only و تطبیق pin مدیر؛ رمز یا OTP وارد خط فرمان نمی‌شود
- بررسی دوباره تخصیص از سرور پیش از هر بار اجرای لانچر
- heartbeat امضاشده ۳۰ ثانیه‌ای؛ نمایش کیس آنلاین تا ۹۰ ثانیه
- امکان بازنشانی ثبت دستگاه توسط مدیر و ثبت مجدد با کد یک‌بارمصرف؛ کلید قبلی باطل می‌شود
- لغو تخصیص باعث بسته‌شدن فرایند لانچری می‌شود که خود GameNet شروع کرده؛ اگر Windows اجازه ندهد، خطا اعلام و تلاش بعدی تکرار می‌شود
- گزارش رویدادهای اکانت/کیس/تخصیص/لانچر بدون ثبت رمز، OTP یا محتوای ایمیل
- فایل پشتیبان `.gnbackup` با رمز مستقل، Argon2id و AES-256-GCM؛ بازیابی محدود به دیتابیس خالی یا دیتابیسی که فقط Vault اولیه دارد
- حفاظت رمز اتصال PostgreSQL با DPAPI LocalMachine در ProgramData
- اسکریپت‌های تنظیم دیتابیس، ساخت و اعتماد گواهی TLS، نصب/حذف Server/Admin/Client و انتشار self-contained Windows x64
- GitHub Actions برای Build/Test/Publish روی Windows

## مواردی که هنوز آماده استفاده عملیاتی نیستند

- ورود خودکار username/password به Steam، Epic یا Zula پیاده‌سازی نشده؛ فعلاً فقط لانچر امضاشده باز می‌شود.
- جریان Steam Guard و ورود کد توسط مدیر هنوز تکمیل نشده است.
- خواندن خودکار ایمیل MFA با حالت کاملاً آفلاین سازگار نیست.
- کلاینت WPF به‌تنهایی Kiosk ویندوز نیست؛ Assigned Access/Shell Launcher/AppLocker و آزمون سیستم‌عامل لازم است.
- سرور با Windows Service واقعی و حساب LocalSystem، شروع خودکار و Recovery actions نصب می‌شود.
- MSI/Setup گرافیکی با Next/Back/Cancel، ارتقا و rollback هنوز ساخته نشده است.
- DPAPI و recovery key برای کلیدهای اصلی گاوصندوق سرور، آزمون واقعی Restore و ممیزی امنیتی مستقل باقی مانده‌اند.

آخرین اجرای CI برای HEAD `efc46540ac26e41470ae3682588377b456784c4b` موفق است: ۳۰ تست ویندوزی، ۷ تست PostgreSQL 17 و انتشار Artifact مستقل Windows x64.

[اجرای موفق Windows Build/Test/Publish و Artifact](https://github.com/alizebal73/aoto-lagin-for-bab/actions/runs/51680429705)

تا پایان آزمون روی کیس مدیر و حداقل یک کیس مشتری، رمز اکانت‌های اصلی را وارد نکن.

## فناوری و پیش‌نیاز ساخت

- .NET 10 SDK و Windows برای ساخت برنامه‌های WPF
- PostgreSQL برای سرور
- در اولین Restore، دسترسی به منبع NuGet لازم است؛ برنامه در زمان اجرا به Cloud یا API مدیریت‌شده خارجی نیاز ندارد.

ساخت و تست:

```powershell
.\scripts\verify.ps1
```

انتشار خروجی‌های self-contained Windows x64:

```powershell
.\scripts\publish.ps1
```

خروجی‌ها در `artifacts/publish/Server`، `Admin`، `Client` و `LauncherInspector` قرار می‌گیرند.

## راه‌اندازی کیس مدیر

۱. در PostgreSQL یک دیتابیس و role مستقل با نام دلخواه بساز. از دیتابیس GameNet 5 استفاده نکن.

۲. PowerShell را با Administrator اجرا کن و Connection String را در ورودی مخفی تنظیم کن:

```powershell
.\scripts\set-database-connection.ps1
```

مقدار با DPAPI LocalMachine در `C:\ProgramData\GameNet\Secrets` ذخیره می‌شود؛ متن رمز دیتابیس در Git یا appsettings قرار نمی‌گیرد.

۳. خروجی‌های Server و Admin را به کیس مدیر منتقل و نصب کن:

```powershell
.\scripts\install.ps1 -Role Server -PublishDirectory .\artifacts\publish\Server
.\scripts\install.ps1 -Role Admin -PublishDirectory .\artifacts\publish\Admin
```

سرور به‌عنوان Windows Service واقعی با حساب LocalSystem و شروع خودکار اجرا می‌شود؛ Recovery actions نیز پس از خطا سرویس را Restart می‌کنند.

۴. گواهی داخلی LAN بساز:

```powershell
.\scripts\setup-lan-certificate.ps1
```

گواهی در LocalMachine نصب می‌شود؛ کلید خصوصی non-exportable می‌ماند و فقط SYSTEM اجازه خواندن آن را می‌گیرد. سرور روی `127.0.0.1:5080` برای پنل مدیر و روی IP خصوصی تنظیم‌شده با HTTPS پورت 5081 برای کلاینت‌ها گوش می‌دهد.

بدون pin گواهی، listener شبکه‌ای فعال نمی‌شود.

## آماده‌سازی کلاینت

۱. فایل عمومی `C:\ProgramData\GameNet\Certificates\GameNetServer.cer` را از کیس مدیر منتقل کن. Private Key را منتقل نکن.

۲. روی کیس مشتری با Administrator اجرا کن:

```powershell
.\scripts\trust-server-certificate.ps1 -CertificatePath .\GameNetServer.cer
```

۳. قبل از نصب کلاینت، فایل `appsettings.json` در پوشه خروجی Client را تنظیم کن:

- `Server.BaseUrl`: نشانی HTTPS کیس مدیر، مثلاً `https://192.168.0.9:5081`
- `Server.CertificateSha256`: مقدار SHA-256 نمایش‌داده‌شده توسط اسکریپت گواهی

۴. کلاینت را نصب کن:

```powershell
.\scripts\install.ps1 -Role Client -PublishDirectory .\artifacts\publish\Client
```

۵. در پنل مدیر کیس را بساز، کد یک‌بارمصرف را روی همان PC وارد و سپس تخصیص سرویس را انجام بده.

## بررسی امن فرم ورود لانچر

ابزار `LauncherInspector` در خروجی انتشار ساخته می‌شود. Steam را روی کیس آزمایشی باز کن، تا صفحه مورد بررسی برو (بدون واردکردن رمز) و در PowerShell اجرا کن:

```powershell
.\artifacts\publish\LauncherInspector\GameNet.Accounts.LauncherInspector.exe steam <SIGNER_SHA256>
```

برای Epic Games معمولاً نام پردازش `EpicGamesLauncher` است:

```powershell
.\artifacts\publish\LauncherInspector\GameNet.Accounts.LauncherInspector.exe EpicGamesLauncher <SIGNER_SHA256>
```

ابزار فقط process id، نتیجه اعتبارسنجی امضای فایل، handle پنجره و مشخصات کنترل‌های UI Automation را ثبت می‌کند. مقدار Name/Value کنترل‌ها، متن صفحه، نام کاربری، ایمیل، رمز و OTP خوانده نمی‌شوند. خروجی باید روی نسخه واقعی لانچر گیم‌نت بررسی شود؛ تا زمانی که کنترل‌های صفحه ورود دقیقاً تأیید نشده‌اند، ورود خودکار فعال نمی‌شود.

## پشتیبان‌گیری و بازیابی

از منوی «پشتیبان‌گیری و بازیابی» فایل `.gnbackup` بساز. رمز پشتیبان باید حداقل ۱۶ نویسه باشد و با رمز اصلی گاوصندوق یکسان نباشد.

بازیابی فقط روی دیتابیس خالی یا دیتابیسی که فقط Vault اولیه دارد ممکن است. بعد از Restore، نشست فعلی قفل می‌شود و باید با رمز اصلی گاوصندوق داخل نسخه پشتیبان دوباره وارد شوی.

## مرز شبکه

- Server و پنل مدیریت روی loopback می‌مانند؛ کلاینت فقط endpointهای ثبت و سرویس‌های مجاز را با HTTPS صدا می‌زند.
- هیچ telemetry یا cloud sync وجود ندارد.
- Firewall اسکریپت نصب، خروجی عمومی خود فایل‌های اجرایی GameNet را مسدود می‌کند؛ لانچرهای Steam/Epic/Zula و خود بازی‌ها جدا هستند و ممکن است برای ورود/بازی اینترنت لازم داشته باشند.
- رمز یا کد MFA در این نسخه به کلاینت تحویل داده نمی‌شود.

## ساخت فایل پیکربندی Kiosk برای Windows Pro\n\nبرای ساخت XML مخصوص Assigned Access multi-app بدون اعمال آن روی سیستم، از `scripts\\new-assigned-access-config.ps1` استفاده کن. راهنمای کامل و نمونه‌ی فهرست EXEها در [CLIENT-LOCKDOWN.md](docs/CLIENT-LOCKDOWN.md) است. اسکریپت هیچ policy یا حساب ویندوزی را تغییر نمی‌دهد.\n\n## تشخیص آمادگی Kiosk

روی هر کیس مشتری با PowerShell Administrator اجرا کن: inspect-kiosk-readiness.ps1 -OutputPath kiosk-readiness.json. این فرمان فقط Edition/Build و قابلیت‌های Kiosk را می‌خواند و هیچ Policy را تغییر نمی‌دهد. برای Windows Pro مسیر Assigned Access restricted user experience را بررسی کن؛ Shell Launcher روی Pro پشتیبانی نمی‌شود.

## مستندات تکمیلی

- [نقشه راه](docs/ROADMAP.md)
- [وضعیت پیاده‌سازی](docs/IMPLEMENTATION-STATUS.md)
- [معماری](docs/ARCHITECTURE.md)
- [خط مبنای امنیت](docs/SECURITY-BASELINE.md)
- [سخت‌سازی Kiosk](docs/CLIENT-LOCKDOWN.md)
- [راهنمای استقرار آزمایشی](docs/DEPLOYMENT.md)

دیتابیس، اسرار، کلید خصوصی TLS، اطلاعات حساب و نسخه‌های پشتیبان نباید وارد GitHub شوند.
