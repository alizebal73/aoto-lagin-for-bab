# خط مبنای امنیت

این سند الزام طراحی است، نه گواه ممیزی مستقل.

## گاوصندوق و کلیدها
- رمز اصلی فقط برای derivation و بازکردن Vault استفاده می‌شود؛ متن آن نباید ذخیره یا log شود.
- محتوای حساس اکانت‌ها با AES-256-GCM و کلید مشتق‌شده با Argon2id محافظت می‌شود.
- کلید خصوصی کلاینت با DPAPI CurrentUser محافظت می‌شود.
- رمز اتصال PostgreSQL در نصب ویندوز با DPAPI LocalMachine در ProgramData ذخیره می‌شود؛ ACL فایل فقط SYSTEM و Administrators را مجاز می‌کند.
- کلید خصوصی TLS non-exportable در LocalMachine نگهداری می‌شود و فقط SYSTEM اجازه خواندن دارد.

## ارتباط شبکه
- بدون TLS pin و گواهی محلی معتبر، Kestrel فقط روی 127.0.0.1:5080 گوش می‌دهد.
- با pin معتبر، سرور روی loopback برای پنل مدیر و IP خصوصی مشخص‌شده روی HTTPS پورت 5081 برای کلاینت‌ها گوش می‌دهد.
- پنل مدیر، endpointهای حساب، دستگاه، تخصیص، گزارش و backup loopback-only هستند.
- ثبت کلاینت از راه LAN فقط HTTPS را می‌پذیرد.
- کلاینت SHA-256 گواهی سرور را pin می‌کند و mismatch یا NameMismatch را رد می‌کند.
- سرور pin را با گواهی موجود در LocalMachine\My تطبیق می‌دهد؛ گواهی یا private key از کیس مدیر خارج نمی‌شود.

## هویت دستگاه و ضدتکرار
- هر کلاینت کلید ECDSA P-256 اختصاصی می‌سازد.
- سرور فقط کلید عمومی را ذخیره می‌کند.
- درخواست‌های خواندن سرویس با method، path، timestamp، nonce و ECDSA signature امضا می‌شوند.
- timestamp بیش از ۹۰ ثانیه اختلاف و nonce تکراری رد می‌شود.
- canonical فعلی فقط برای GET بدون body است؛ endpointهای دارای body باید body hash را نیز امضا کنند.

## اجرای لانچر
- مسیر EXE باید محلی و کامل باشد؛ مسیر UNC پذیرفته نمی‌شود.
- WinVerifyTrust در حالت cache-only امضای Authenticode را بررسی می‌کند و SHA-256 گواهی ناشر باید با pin مدیر یکسان باشد.
- هیچ رمز/OTP/نام کاربری در command line، Clipboard یا log قرار نمی‌گیرد.
- این کنترل جایگزین Kiosk و محدودسازی اجرای برنامه در خود ویندوز نیست.
- heartbeat هر ۳۰ ثانیه وضعیت مجوز را تازه می‌کند؛ لغو تخصیص یا disable دستگاه، فرایندهای لانچری را که GameNet شروع کرده به‌صورت کنترل‌شده می‌بندد. عدم دسترسی Windows برای kill باید به رابط گزارش شود و retry باقی بماند.

## پشتیبان‌گیری
- فایل backup مستقل با رمز جداگانه، Argon2id و AES-256-GCM رمزگذاری می‌شود.
- Restore فقط روی دیتابیس خالی یا دیتابیسی که فقط Vault اولیه دارد مجاز است.
- گواهی TLS و private key در backup قرار نمی‌گیرند.

## خارج از دامنه فعلی
- credential grant و ورود خودکار لانچر
- Steam Guard و MFA عملیاتی
- Kiosk واقعی در سطح Windows
- MSI/Setup گرافیکی رسمی با upgrade/rollback
- ممیزی امنیتی مستقل و آزمون عملی روی سخت‌افزار گیم‌نت

هیچ ادعای جلوگیری صددرصدی از سرقت رمز مجاز نیست؛ در هر وضعیت مبهم باید fail-closed عمل شود.


## سرویس ویندوز
- API به‌صورت Windows Service واقعی اجرا می‌شود و LocalSystem را برای DPAPI LocalMachine و کلید خصوصی TLS استفاده می‌کند.
- نام سرویس GameNetAccountsServer است؛ Startup روی Automatic و Recovery action روی Restart تنظیم می‌شود.
- حذف سرویس نباید دیتابیس PostgreSQL، فایل DPAPI، کلیدها، گواهی TLS یا backup را پاک کند.
