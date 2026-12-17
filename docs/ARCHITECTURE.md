# معماری سامانه

## نمای کلی

- کیس مدیر: WPF Admin + ASP.NET Core Server + PostgreSQL.
- کیس مشتری: WPF Client؛ در مرحله بعد Client Agent برای عملیات محلی.
- سرویس مدیریت فقط روی loopback و/یا HTTPS شبکه داخلی اجرا می‌شود. هیچ API ابری یا telemetry وجود ندارد.
- خود Steam/Epic/Game برای ورود به حساب ممکن است اتصال اینترنتی مستقل لازم داشته باشند.

## ثبت کلاینت

1. مدیر یک Device با StationCode یکتا ثبت می‌کند.
2. سرور کد تصادفی ۳۲ بایتی با اعتبار ۳۰ دقیقه صادر می‌کند و فقط SHA-256 آن را نگه می‌دارد.
3. کلاینت ECDSA P-256 می‌سازد و SPKI عمومی را همراه کد ثبت ارسال می‌کند.
4. سرور کد را با مقایسه constant-time بررسی و در تراکنش، یک‌بارمصرف می‌کند؛ کلید عمومی را به Device می‌پیوندد.
5. کلاینت کلید خصوصی PKCS#8 را با DPAPI CurrentUser محافظت کرده و فقط blob رمزگذاری‌شده را روی دیسک خود نگه می‌دارد.

## احراز هویت درخواست کلاینت

- Headerها: DeviceId، timestamp، nonce تصادفی ۱۶ بایتی، signature.
- داده امضاشده: HTTP method، path + query، timestamp و متن nonce.
- الگوریتم: ECDSA P-256 با SHA-256 و قالب IEEE P1363.
- سرور clock skew حداکثر ۹۰ ثانیه را می‌پذیرد و SHA-256 nonce را با unique index ذخیره می‌کند تا replay رد شود.
- این نسخه فقط GET بدون body را با این قالب امضا می‌کند. هر endpoint دارای body باید body hash را نیز در canonical signature بگنجاند.

## سرویس‌های قابل مشاهده کلاینت

`GET /api/v1/client/me/services` فقط پس از امضای معتبر، سرویس‌های دارای تخصیص فعال همان Device را برمی‌گرداند. هیچ رمز، نام کاربری، متن ایمیل یا secret به این endpoint داده نمی‌شود.

## TLS در LAN

- بدون CertificateSha256، سرور فقط روی `127.0.0.1:5080` گوش می‌دهد.
- با تنظیم TLS pin، سرور روی loopback و IP خصوصی مشخص‌شده با HTTPS گوش می‌دهد.
- کلاینت SHA-256 certificate pin و hostname را بررسی می‌کند؛ هیچ callback قبول‌کننده همه گواهی‌ها وجود ندارد.
- گواهی خودامضا از طریق Windows Certificate Store نصب می‌شود و فایل عمومی به مشتری‌ها منتقل می‌شود.

## مرحله بعد

Client Agent، heartbeat و session control، manifest مجاز لانچر، کنترل هویت پردازش/پنجره، و grantهای کوتاه‌عمر credential جداگانه اضافه می‌شوند. تا آن زمان کلاینت فقط سرویس مجاز را نمایش می‌دهد و ورود خودکار انجام نمی‌دهد.
