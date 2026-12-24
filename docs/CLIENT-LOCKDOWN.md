# سخت‌سازی کیس مشتری و حالت Kiosk

## وضعیت فعلی

کلاینت WPF در این نسخه فقط یک برنامه در سطح رابط کاربری است و به‌تنهایی Windows Kiosk یا مرز امنیتی نیست. Fullscreen/TopMost بودن، Task Manager، Explorer، میانبرهای سیستمی یا اجرای ابزارهای دیگر را مسدود نمی‌کند.

بنابراین تا تکمیل و آزمون سیاست OS-level، کلاینت برای استفاده بدون نظارت روی کیس مشتری آماده نهایی نیست.

## تفاوت Windows Pro و Enterprise

برای کیس‌های مشتری که Windows 10 Pro دارند:

- Assigned Access در Windows Pro پشتیبانی می‌شود.
- حالت single-app در Assigned Access برای UWP/Microsoft Edge است؛ برای کلاینت WPF باید حالت restricted user experience / multi-app بررسی شود.
- Shell Launcher روی Windows Pro پشتیبانی نمی‌شود؛ برای آن Windows Enterprise، Education یا IoT Enterprise لازم است.

برای کیس مدیر با Windows Enterprise/LTSC، Shell Launcher از نظر Edition قابل بررسی است؛ اما لازم نیست مدیر در Kiosk محدود شود.

منابع رسمی:
- Assigned Access و Editionهای پشتیبانی‌شده: https://learn.microsoft.com/en-us/windows/configuration/assigned-access/overview
- مقایسه Single-app و Multi-app Kiosk: https://learn.microsoft.com/windows/configuration/kiosk/
- Shell Launcher و Editionهای پشتیبانی‌شده: https://learn.microsoft.com/en-us/windows/configuration/kiosk-shelllauncher
- Assigned Access CSP و محدودیت Shell Launcher روی Pro: https://learn.microsoft.com/windows/client-management/mdm/assignedaccess-csp

## تشخیص بدون تغییر تنظیمات

روی هر کیس مشتری، PowerShell را با Administrator اجرا کن:

    .\scripts\inspect-kiosk-readiness.ps1 -OutputPath .\kiosk-readiness.json

این اسکریپت فقط Edition، Build، feature state، وضعیت AppIDSvc و کاربر فعلی را می‌خواند و JSON می‌سازد. هیچ حسابی ایجاد نمی‌کند و هیچ Kiosk/Firewall/Registry/Policy را تغییر نمی‌دهد.

## مسیر پیشنهادی برای کیس‌های Pro

1. یک حساب محلی استاندارد و غیر Administrator مخصوص مشتری بساز.
2. از Assigned Access در حالت restricted user experience (multi-app) استفاده کن؛ فقط GameNet Client، لانچرهای مجاز و پردازش‌های لازم را در فهرست قرار بده.
3. حساب مدیر ویندوز را جدا نگه دار و دسترسی آن را برای تعمیر حفظ کن.
4. اگر به جای دسکتاپ محدود، جایگزینی کامل Explorer لازم است، Windows Pro کافی نیست؛ نسخه پشتیبانی‌شده Enterprise/Education/IoT لازم خواهد بود.
5. قبل از انتشار روی همه کیس‌ها، یک PC آزمایشی را خارج از ساعات کاری تنظیم کن.

## مسیر پیشنهادی برای Enterprise

Shell Launcher می‌تواند برنامه Win32 را به‌جای Explorer اجرا کند؛ اما Shell Launcher به‌تنهایی اجرای سایر برنامه‌ها را مسدود نمی‌کند. باید با سیاست application control مناسب و آزمون دقیق تکمیل شود.

## معیار پذیرش

- [ ] Edition/Build هر کیس ثبت شده است.
- [ ] حساب استاندارد مشتری و حساب مدیر جدا هستند.
- [ ] کلاینت فقط به‌عنوان برنامه مجاز اجرا می‌شود.
- [ ] Task Manager، Explorer، Run، PowerShell و برنامه‌های غیرمجاز مطابق سیاست محدود شده‌اند.
- [ ] راه خروج اضطراری مدیر کار می‌کند.
- [ ] Alt+Tab، کلید Windows، Ctrl+Shift+Esc، Ctrl+Alt+Del، Restart، Crash کلاینت و قطع سرور آزمایش شده‌اند.
- [ ] مدیر می‌تواند مستقل از حساب مشتری وارد ویندوز شود و تعمیر کند.

## هشدار

در این مرحله هیچ سیاست Kiosk به‌صورت خودکار اعمال نمی‌شود. اعمال اشتباه Assigned Access یا Shell Launcher ممکن است کاربر را از سیستم بیرون نگه دارد؛ اول یک کیس آزمایشی، سپس rollout.


## وضعیت آنلاین
- کلاینت هر ۳۰ ثانیه از endpoint امضاشده فهرست سرویس‌ها استفاده می‌کند؛ این درخواست همچنین LastSeenAtUtc را در سرور به‌روز می‌کند.
- پنل مدیر کیس را در صورت مشاهده در ۹۰ ثانیه اخیر آنلاین نشان می‌دهد.
- صرف قطع heartbeat به معنی توقف فوری بازی نیست؛ در صورت عدم ارتباط، کلاینت اجرای لانچر جدید را fail-closed متوقف می‌کند. اگر مدیر تخصیص/اکانت را لغو کند یا خود دستگاه را غیرفعال کند، کلاینت در heartbeat بعدی فقط فرایند لانچری را که GameNet آغاز کرده می‌بندد و در صورت منع Windows تلاش بعدی را نگه می‌دارد. اگر خود بازی به فرایند جداگانه تبدیل شده باشد، بستن آن تضمین نشده است.


## واکنش به لغو تخصیص
- کلاینت در heartbeat امضاشده هر ۳۰ ثانیه، فهرست مجوزهای جاری را دریافت می‌کند.
- اگر یک سرویس از تخصیص‌ها حذف شود، کلاینت همان فرایند لانچری را که GameNet برای آن سرویس اجرا کرده ابتدا با درخواست بستن پنجره و سپس در صورت نیاز با پایان‌دادن process tree متوقف می‌کند.
- اگر خود دستگاه غیرفعال یا کلیدش باطل شود، کلاینت فرایندهای لانچرِ تحت مالکیت GameNet را متوقف می‌کند.
- این اقدام برنامه‌ای را که کاربر خارج از GameNet اجرا کرده هدف نمی‌گیرد و پایان یک بازیِ از قبل جداشده از فرایند لانچر را تضمین نمی‌کند؛ کنترل Kiosk و Windows policy همچنان لازم است.


## سازگاری Windows Pro در کیس‌های مشتری
- برای کلاینت WPF روی Windows Pro مسیر مناسب، Assigned Access در حالت restricted user experience / multi-app است؛ single-app Assigned Access برای UWP/Microsoft Edge است.
- Shell Launcher روی Pro در دسترس نیست؛ این قابلیت به Enterprise/Education/IoT Enterprise نیاز دارد.
- در Windows 10 نسخه 2004 و جدیدتر، AppLocker پس از به‌روزرسانی لازم می‌تواند روی همه Editionها policy را enforce کند؛ روی هر کیس باید وضعیت servicing و Application Identity service بررسی شود.
- منابع رسمی:
  - https://learn.microsoft.com/en-us/windows/configuration/assigned-access/overview
  - https://learn.microsoft.com/windows/configuration/kiosk/
  - https://learn.microsoft.com/windows/configuration/shell-launcher/
  - https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/applocker/requirements-to-use-applocker
