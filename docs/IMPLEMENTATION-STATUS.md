# وضعیت پیاده‌سازی

آخرین به‌روزرسانی: 2026-12-17

## پیاده‌سازی‌شده در شاخه کاری

### هسته محصول و امنیت
- [x] Solution و پروژه‌های Contracts / Security / Server / Admin / Client / LauncherInspector
- [x] .NET 10، WPF، ASP.NET Core، EF Core و PostgreSQL
- [x] کاتالوگ Steam، Epic Games، Zula، Gmail، Outlook، Yahoo و سرویس سفارشی
- [x] گاوصندوق AES-256-GCM و Argon2id
- [x] بازکردن/قفل‌کردن گاوصندوق، نشست موقت مدیر و قفل خودکار
- [x] تغییر رمز اصلی بدون نگهداری متن رمز
- [x] ذخیره امن اتصال PostgreSQL با DPAPI LocalMachine در ProgramData
- [x] ممنوعیت ثبت اسرار/کلید/DB/Backup در Git

### مدیریت مدیر
- [x] پنل WPF داشبورد
- [x] افزودن/ویرایش/غیرفعال‌سازی اکانت
- [x] ثبت mailbox و اتصال mailbox بازیابی به حساب دارای MFA ایمیلی
- [x] ثبت و مدیریت کیس‌ها
- [x] کد Enrollment یک‌بارمصرف با انقضای ۳۰ دقیقه
- [x] ماتریس تخصیص حساب به کیس و سرویس
- [x] جلوگیری از تخصیص فعال یک اکانت به چند کیس
- [x] مدیریت مسیر و گواهی ناشر لانچر
- [x] گزارش رویدادهای مدیریتی بدون رمز/OTP/متن ایمیل
- [x] فایل backup مستقل و رمزگذاری‌شده و صفحه Restore روی دیتابیس خالی

### کلاینت و ارتباط داخلی
- [x] ثبت کلاینت با کلید ECDSA P-256
- [x] حفاظت کلید خصوصی کلاینت با DPAPI CurrentUser
- [x] امضای درخواست، timestamp و nonce ضد replay
- [x] TLS داخلی LAN با certificate pinning
- [x] کلاینت فقط سرویس‌های تخصیص‌یافته همان کیس را دریافت می‌کند
- [x] بررسی مجدد تخصیص از سرور پیش از اجرای هر لانچر
- [x] جلوگیری از اجرای نمونه دوم همان لانچر روی یک کیس
- [x] اجرای EXE فقط پس از WinVerifyTrust cache-only و pin مدیر
- [x] ابزار LauncherInspector بدون خواندن محتوای فیلدها

### نصب و انتشار
- [x] اسکریپت Restore/Build/Test
- [x] انتشار self-contained Windows x64 برای Server/Admin/Client/Inspector
- [x] اسکریپت نصب و حذف اجزا
- [x] اجرای Server هنگام بوت از Task Scheduler با SYSTEM
- [x] اسکریپت DPAPI برای رمز اتصال PostgreSQL
- [x] اسکریپت ساخت/اعتماد گواهی LAN
- [x] قانون Firewall برای مسدودسازی خروجی Internet خود فایل‌های اجرایی GameNet
- [x] GitHub Actions برای Build/Test/Publish ویندوزی

## هنوز تکمیل نشده — مانع استفاده عملیاتی

### ورود و MFA
- [ ] اجرای کنترل‌شده ورود خودکار Steam/Epic/Zula
- [ ] دریافت رمز فقط پس از اثبات پردازش/پنجره/فیلد ورود
- [ ] تحویل کوتاه‌عمر و یک‌بارمصرف credential فقط برای همان Device/Account/Session
- [ ] ورود مرحله‌ای با UI Automation نسخه‌محور و fail-closed
- [ ] درخواست کد Steam Guard توسط کلاینت و ورود دستی کد توسط مدیر
- [ ] دریافت خودکار ایمیل عمداً خارج از حالت کاملاً آفلاین است و در نسخه LAN-only فعال نمی‌شود

### قفل کیس مشتری
- [ ] ثبت Edition/Build دقیق ویندوز هر کیس
- [ ] پیاده‌سازی و آزمون سیاست Kiosk/Shell Launcher/AppLocker متناسب با Edition
- [ ] مسیر خروج اضطراری مدیر و آزمون بعد از Restart/Crash/قطع شبکه
- [ ] کلاینت WPF به‌تنهایی مرز امنیتی Windows نیست

### بهره‌برداری
- [ ] Build/Test سبز برای آخرین HEAD و بررسی گزارش‌های CI
- [ ] آزمون واقعی backup/restore روی دیتابیس تازه و تست بازیابی رمز اصلی
- [ ] آزمون عملی TLS و نصب روی کیس مدیر و دو کیس مشتری
- [ ] Windows Service واقعی به‌جای Task Scheduler
- [ ] MSI/Setup با Next/Back/Cancel، انتخاب مسیر، ارتقا، rollback و حذف
- [ ] ممیزی امنیتی مستقل، بررسی ترافیک و تست بدافزار/سخت‌سازی سیستم

## خط قرمز استفاده

تا وقتی Build/Test آخرین HEAD سبز نشده، backup/restore عملاً آزمایش نشده، Kiosk کیس مشتری تأیید نشده و جریان ورود لانچر تست عملی نشده است، رمز واقعی و حیاتی وارد سیستم نکن.

## گام بعد

1. سبزکردن CI روی آخرین commit و رفع تمام خطاها
2. اجرای LauncherInspector روی Steam/Epic/Zula واقعی
3. طراحی و تست adapter برای تشخیص صفحه ورود/Steam Guard
4. پیاده‌سازی MFA دستی مدیر و grant یک‌بارمصرف
5. سخت‌سازی Kiosk روی یک کیس آزمایشی
