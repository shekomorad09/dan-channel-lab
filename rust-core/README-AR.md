# DanChannel — نواة Rust (Phase 1)

نواة خفيفة متعددة المنصات (Windows + Linux) لقناة دان: بروتوكول
proto3 مكتوب النوع، هوية ed25519، اتفاق جلسة x25519 + BLAKE3 KDF،
اكتشاف mDNS، نقل ملفات بثّي 64KiB، وIPC محلي (Named Pipes /
Unix Domain Sockets). التغطية الكاملة للبروتوكول القديم في
[COVERAGE-AR.md](COVERAGE-AR.md).

## البنية
- `protocol/danchannel.proto` — كل الرسائل (Envelope + oneof).
- `core/` — مكتبة + ثنائي `danchannel-core`
  (`config/protocol/crypto/discovery/transport/transfer/ipc`).
- الإطار: 4 بايت uint32 Big-Endian + حدّ أقصى 2MiB قبل التخصيص.

## قرار النقل: tokio-rustls + rustls بدل quinn/QUIC
quinn يسحب rustls أصلًا ويضيف UDP/QUIC كاملًا؛ TCP + TLS 1.3 أخف
وأبسط لشبكة محلية/loopback ويساعد هدف RAM الخامل ≤8MiB. مزوّد
التشفير ring (لا aws-lc-rs الأثقل بناءً). شهادات DER مثبّتة
للأجهزة المقترنة، بلا جذور WebPKI عامة.

## التبعيات (فقط المسموحة)
tokio (features دنيا: rt/net/io-util/time/sync/fs/signal)، prost +
prost-build، ed25519-dalek، x25519-dalek، blake3، mdns-sd، tracing +
tracing-subscriber، thiserror، anyhow، rustls + tokio-rustls.
بلا serde (إعدادات key=value تُحلَّل يدويًا)، بلا rand (انتروبيا نظام
التشغيل: /dev/urandom أو BCryptGenRandom).

## البناء والاختبار
يحتاج `protoc` في PATH (prost-build).
```sh
cd core
cargo build --release
cargo test --release
cargo clippy --release --all-targets -- -D warnings
```

## الاستخدام
```sh
danchannel-core identity [--save identity.txt]
danchannel-core hash-file <path>
danchannel-core transfer-demo <src> <dst>   # يطبع peak RSS
danchannel-core daemon [127.0.0.1:47615]    # Ctrl+C / SIGTERM رشيق
danchannel-core idle                        # قياس RAM خامل
```

## قياس RAM بصدق
الهدف ≤8MiB خاملًا. القياس في CI على Windows وLinux: تشغيل `daemon` فعليًا (runtime+listener)
وأخذ RSS/WorkingSet خارجيًا، ونقل 50MB بـ `transfer-demo` الذي يطبع
ذروة RSS ذاتيًا (VmHWM على Linux / PeakWorkingSetSize على Windows).
الأرقام الفعلية في تقرير التسليم وملف `ram-report.txt` كمخرَج CI —
لا تُدّعى أرقام قبل القياس.

## تخطيط ZIP والمختبر
الـZIP لقطة مصدر بمسارات `DanChannel/**` (standalone: `core/` +
`protocol/` + `.github/workflows/`). في مختبر GitHub تُرفع تحت
`rust-core/` والـworkflow في جذر المستودع بمسارات `rust-core/**`؛
عند فك الـZIP كمستودع مستقل انقل محتوى `DanChannel/` للجذر وعدّل
`working-directory` في الـworkflow إلى `core`.

## حدود صريحة
TLS: إعدادات rustls فقط — لا اتصال TLS حي بعد. mDNS بعلم `--mdns`
اختياري. IPC وحدة مكتبة (UDS/Named Pipe) غير مدمجة في daemon بعد.
تنفيذ إجراءات الملفات مرحلة تالية؛ daemon الحالي يفرض قائمة المؤلف
والبصمة المقترنة ويرفض الحساس افتراضيًا.

## الأمان
- إجراءات حساسة بموافقة صريحة، الافتراضي رفض، nonce + بصمة أمر.
- قائمة سماح مؤلف + بصمات أجهزة مقترنة؛ فارغة = رفض.
- سجن مسارات مع وعي symlink/reparse؛ أسماء مرفقات منقّاة (bidi/ADS).
- ملف هوية محلي: Unix بصلاحية 0600، Windows يعتمد ACL المجلد
  (DPAPI مرحلة لاحقة). البذرة سرّ: لا تُسجَّل ولا تُرسَل.
