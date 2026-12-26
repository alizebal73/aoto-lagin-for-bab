# تولید فایل Assigned Access برای Windows Pro

این مرحله فقط یک فایل XML برای Restricted User Experience چندبرنامه‌ای می‌سازد. اسکریپت به سیستم policy اعمال نمی‌کند، WMI Bridge را اجرا نمی‌کند، حساب ایجاد نمی‌کند و هیچ registry یا firewall setting را تغییر نمی‌دهد.

## چرا این مسیر برای کیس مشتری Pro است؟

- Assigned Access در Windows Pro برای Restricted User Experience / multi-app پشتیبانی می‌شود.
- Single-app Assigned Access برای UWP/Microsoft Edge است؛ برای کلاینت WPF باید حالت multi-app را بررسی کرد.
- Shell Launcher روی Windows Pro پشتیبانی نمی‌شود؛ برای Shell Launcher باید Edition سازگار Enterprise/Education/IoT Enterprise داشته باشی.
- Assigned Access باید فقط به یک حساب محلی استاندارد و غیر Administrator تخصیص داده شود.

منابع رسمی:
- Assigned Access editions: https://learn.microsoft.com/en-us/windows/configuration/assigned-access/overview
- Multi-app quickstart and PowerShell/WMI Bridge application: https://learn.microsoft.com/en-us/windows/configuration/assigned-access/quickstart-restricted-user-experience
- Assigned Access configuration file / existing local account: https://learn.microsoft.com/en-us/windows/configuration/assigned-access/configuration-file
- Shell Launcher editions and limitations: https://learn.microsoft.com/en-us/windows/configuration/shell-launcher/

## تولید فایل XML (بدون اعمال)

PowerShell 5.1 شصت‌وچهاربیتی را با Administrator باز کن. یک حساب محلی استاندارد مشتری باید از قبل وجود داشته باشد؛ اسکریپت آن را نمی‌سازد.

نمونه:

```powershell
.\scripts\new-assigned-access-config.ps1 `
  -CustomerAccount ".\GameNetPlayer" `
  -ClientExecutablePath "C:\Program Files\GameNet\Client\GameNet.Accounts.Client.exe" `
  -AllowedExecutablePaths @(
    "C:\Program Files (x86)\Steam\Steam.exe",
    "C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe",
    "D:\Games\Example\Game.exe"
  ) `
  -OutputPath ".\GameNet-AssignedAccess.xml"
```

مسیرها فقط مثال هستند؛ باید روی همان کیس وجود داشته باشند. فهرست را با EXEهای واقعی لانچرها، خود بازی‌ها و helperهایی که واقعاً لازم‌اند تکمیل کن. میان‌بر مشترک `GameNet Launcher.lnk` باید با نصب Client ایجاد شده باشد؛ مولد آن را در StartLayout پین می‌کند. اسکریپت مسیر UNC، مسیر ناقص، فایل موجودنباشد، و حساب Administrator را رد می‌کند و فقط مسیرهای دقیق EXE را داخل XML می‌نویسد.

کلاینت GameNet به‌صورت پیش‌فرض هنگام ورود حساب مشتری auto-launch می‌شود. برای ساخت XML بدون auto-launch از `-DoNotAutoLaunchClient` استفاده کن.

## قبل از اعمال

۱. XML را بازبینی کن و از وجود EXEهای لازم برای Steam/Epic/Zula، بازی‌ها، anti-cheat و اجزای وابسته مطمئن شو.

۲. ابتدا روی یک کیس آزمایشی خارج از ساعات کار تست کن. Assigned Access multi-app از allowlist استفاده می‌کند؛ برنامه یا helper جاافتاده ممکن است اجرا نشود.

۳. راه ورود مدیر ویندوز و مسیر حذف Assigned Access را پیش از فعال‌کردن policy آزمایش کن.

۴. Assigned Access را فقط با روش رسمی MDM Bridge WMI Provider، provisioning package یا MDM اعمال کن. اگر از PowerShell/WMI Bridge استفاده می‌شود، فرمان باید با حساب SYSTEM اجرا شود. این اسکریپت عمداً آن مرحله را اجرا نمی‌کند.

## مرزها و خطرها

- XML تولیدشده، AppLocker policy جداگانه نیست؛ Assigned Access restricted experience خودش policyهای مربوط به تجربه محدود را اعمال می‌کند.
- Shell Launcher برای Windows Pro قابل استفاده نیست.
- AppLocker path rule برای مسیرهایی که کاربر استاندارد می‌تواند در آن‌ها فایل بنویسد امن نیست؛ پوشه Program Files مناسب‌تر از Downloads/Temp/Profile است.
- مسیر EXE لانچر به‌تنهایی تضمین نمی‌کند تمام child-processها یا anti-cheatها مجاز خواهند بود.
- از allow rule سراسری روی مسیرهای writable یا wildcardهایی که همه EXEها را باز می‌گذارند استفاده نکن.
- هیچ Policy در این مرحله خودکار اعمال نمی‌شود؛ rollout فقط پس از آزمون دستی و حفظ حساب مدیر انجام شود.


## اعتبارسنجی PowerShell
تمام اسکریپت‌های `scripts/*.ps1` پیش از Build در GitHub Actions با parser خود Windows PowerShell 5.1 بررسی می‌شوند. این مرحله فقط syntax را بررسی می‌کند و هیچ policy یا تنظیم ویندوزی را اعمال نمی‌کند.
