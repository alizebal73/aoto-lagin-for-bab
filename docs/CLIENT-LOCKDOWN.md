# سخت‌سازی کیس مشتری و حالت Kiosk

## وضعیت فعلی

کلاینت WPF در این نسخه فقط یک لانچر تمام‌صفحه/محدود در سطح رابط کاربری نیست و هنوز سیاست OS-level برای بستن کامل ویندوز روی یک برنامه نصب نمی‌کند. حتی اگر پنجره تمام‌صفحه و TopMost باشد، کاربر می‌تواند از میانبرها، Task Manager، Explorer یا ابزارهای دیگر ویندوز خارج شود.

بنابراین **تا تکمیل و آزمون سیاست Kiosk، کلاینت برای استفاده بدون نظارت روی کیس مشتری آماده نهایی نیست**.

## اصول طراحی

1. مشتری باید با یک حساب Windows استاندارد و غیر Administrator وارد شود.
2. Admin ویندوز و حساب سرویس سرور باید جدا بمانند.
3. فایل‌های برنامه در Program Files نصب شوند؛ کاربر مشتری فقط Read/Execute داشته باشد.
4. اسرار، دیتابیس، گواهی خصوصی و backup در پروفایل مشتری یا پوشه نصب قرار نگیرند.
5. محدودیت اجرای برنامه‌ها باید در سطح Windows policy اعمال شود؛ WPF به‌تنهایی مرز امنیتی نیست.
6. خاموش‌کردن Kiosk یا خروج مدیریتی باید فقط با حساب ویندوز مدیر گیم‌نت ممکن باشد.
7. سیاست باید راه بازیابی محلی داشته باشد تا خرابی کلاینت باعث قفل‌شدن کیس نشود.

## وابستگی به Windows Edition

قابلیت‌های Assigned Access، Shell Launcher، Keyboard Filter و AppLocker از نظر نسخه و Edition ویندوز شرایط متفاوتی دارند. قبل از اعمال هر سیاست باید Edition، Build و قابلیت‌های واقعاً نصب‌شده روی هر کیس بررسی شوند. نباید فرض کرد یک تنظیم مخصوص Enterprise روی Windows Pro هم اجرا می‌شود.

مرجع رسمی برای بررسی:
- [Assigned Access](https://learn.microsoft.com/windows/configuration/assigned-access/)
- [Shell Launcher](https://learn.microsoft.com/windows/configuration/shell-launcher/)
- [AppLocker](https://learn.microsoft.com/windows/security/application-security/application-control/app-control-for-business/applocker/)

## مراحل پذیرش Kiosk

- [ ] ثبت Edition/Build دقیق ویندوز هر کیس
- [ ] ایجاد حساب محلی استاندارد GameNetPlayer
- [ ] تعیین روش Kiosk پشتیبانی‌شده برای همان Edition
- [ ] محدودکردن اجرای PowerShell، CMD، Registry Editor، Task Manager و برنامه‌های غیرمجاز، بدون مسدودکردن اجزای لازم ویندوز
- [ ] تعیین shell یا Assigned Access برای GameNet Client
- [ ] تعریف راه خروج/تعمیر فقط برای مدیر
- [ ] آزمون Alt+Tab، Win، Ctrl+Shift+Esc، Ctrl+Alt+Del، Explorer، Run، PowerShell، نصب برنامه و خروج از حساب
- [ ] آزمون بعد از Restart، قطع شبکه، توقف سرور و Crash کلاینت
- [ ] تأیید اینکه مدیر می‌تواند با حساب مجزا وارد ویندوز و تعمیر کند

## نکته امنیتی

هیچ‌کدام از این تنظیمات در این مرحله خودکار اعمال نمی‌شوند؛ اعمال اشتباه Shell یا AppLocker ممکن است کیس را غیرقابل استفاده کند. ابتدا Edition/Build را ثبت و یک کیس آزمایشی را خارج از ساعات کار آماده و تست می‌کنیم، سپس سیاست را روی بقیه کیس‌ها منتشر می‌کنیم.
