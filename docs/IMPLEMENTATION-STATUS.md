# وضعیت پیاده‌سازی

آخرین به‌روزرسانی: 2026-12-25

## پیاده‌سازی‌شده در شاخه کاری

### هسته محصول و امنیت
- [x] .NET 10، WPF، ASP.NET Core، EF Core و PostgreSQL
- [x] گاوصندوق AES-256-GCM و Argon2id، تغییر رمز اصلی، قفل خودکار و نشست موقت مدیر
- [x] مدیریت اکانت‌ها و صندوق‌های ایمیل بازیابی از پنل
- [x] DPAPI LocalMachine برای رمز اتصال PostgreSQL در ProgramData
- [x] DPAPI CurrentUser برای کلید خصوصی کلاینت

### مدیریت مدیر
- [x] پنل WPF حساب‌ها، کیس‌ها و تخصیص
- [x] ثبت کیس و کد Enrollment یک‌بارمصرف ۳۰ دقیقه‌ای
- [x] جلوگیری از تخصیص فعال یک اکانت به چند کیس
- [x] پروفایل مرکزی لانچر و بررسی امضای فایل روی کیس مدیر
- [x] گزارش رویدادهای مدیریتی و پنل مشاهده
- [x] پنل ساخت فایل backup و restore روی دیتابیس خالی/Vault اولیه

### سرور و کلاینت
- [x] ثبت کلاینت با ECDSA P-256 و احراز درخواست امضاشده با timestamp و nonce ضد replay
- [x] کلاینت فقط سرویس‌های تخصیص‌یافته همان کیس را دریافت می‌کند
- [x] بررسی مجدد تخصیص از سرور پیش از اجرای لانچر
- [x] جلوگیری از اجرای نمونه دوم همان لانچر روی یک کیس
- [x] WinVerifyTrust cache-only و تطبیق SHA-256 گواهی ناشر پیش از اجرای EXE
- [x] HTTPS واقعی LAN روی IP خصوصی و پورت 5081، با پنل مدیریت loopback روی 5080
- [x] سرور بدون گواهی معتبر فقط loopback را باز می‌کند
- [x] certificate pinning در کلاینت

### نصب و انتشار
- [x] اسکریپت تنظیم DPAPI اتصال دیتابیس
- [x] اسکریپت ساخت/اعتماد گواهی TLS و تنظیم Firewall
- [x] اسکریپت نصب/حذف Server/Admin/Client
- [x] اجرای Server به‌صورت Windows Service با نام داخلی `GameNetAccountsServer`، حساب LocalSystem و Recovery actions
- [x] انتشار self-contained Windows x64
- [x] GitHub Actions برای Build/Test/Publish ویندوزی
- [x] تست مهاجرت EF Core و احراز دستگاه/جلوگیری از replay روی PostgreSQL 17 در CI
- [x] تست DPAPI CurrentUser و امضای کلید هویت کلاینت روی Windows

## هنوز تکمیل نشده — مانع استفاده عملیاتی

### ورود و MFA
- [ ] ورود خودکار username/password به Steam/Epic/Zula
- [ ] credential grant کوتاه‌عمر و یک‌بارمصرف فقط برای همان Device/Account/Session
- [ ] UI Automation نسخه‌محور و fail-closed برای صفحه ورود
- [ ] جریان Steam Guard و تأیید دستی کد توسط مدیر
- [ ] دریافت خودکار ایمیل MFA؛ این قابلیت با حالت کاملاً آفلاین سازگار نیست

### سخت‌سازی کیس مشتری
- [x] اسکریپت فقط‌خواندنی تشخیص Edition/Build و آمادگی Kiosk
- [ ] Kiosk واقعی با Assigned Access/Shell Launcher/AppLocker متناسب با Windows Edition
- [ ] حساب محلی استاندارد مشتری و حساب مدیر جدا
- [ ] راه خروج اضطراری مدیر و آزمون پس از Restart/Crash/قطع شبکه

### بهره‌برداری
- [x] .NET CI سبز: Restore، Build و Test روی HEAD قبلی؛ تست‌های آخرین HEAD در انتظار تکمیل هستند
- [x] Windows Build/Test/Publish سبز و Artifact `GameNet-Windows-x64` بارگذاری شده؛ جدیدترین Artifact باید پس از اجرای آخرین HEAD مجدداً بررسی شود
- [ ] آزمون عملی TLS روی کیس مدیر و مشتری
- [ ] آزمون واقعی backup/restore روی دیتابیس تازه

- [ ] MSI/Setup گرافیکی با Next/Back/Cancel، انتخاب مسیر، upgrade و rollback
- [ ] ممیزی امنیتی مستقل

## خط قرمز استفاده

تا وقتی CI آخرین HEAD سبز نشده، TLS و Restore روی ویندوز واقعی آزمایش نشده و Kiosk کیس مشتری تأیید نشده است، اطلاعات اکانت‌های اصلی را وارد نکن.
