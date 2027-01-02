# تغطية البروتوكول القديم → النواة الجديدة (DanChannel Phase 1)

مصادر الاستخراج: `PROTOCOL-AR.md` + `PROTOCOL-ADDENDUM-AR.md` +
`المتطلبات-الكاملة-والهدف.md` (حزمة مراجعة 2 يناير 2027).
لا وظيفة ضائعة: كل نوع/إجراء/حالة حدّية قديمة لها مقابل في
`protocol/danchannel.proto` أو في وحدات النواة.

## أنواع الرسائل

| القديم | الجديد (proto) | ملاحظة |
|---|---|---|
| `chat` عرض فقط، رد done بمعاينة | `ChatMessage` + `TextMessage`/`MessageAck` | نص UTF-8 مختلط عربي/إنجليزي |
| `command` من قائمة السماح | `CommandMessage` + `Action` + `CommandArgs` | لا تنفيذ حر أبدًا |
| `code` عرض فقط، لا يُنفذ تلقائيًا | `CodeMessage` (language/title/text) | نفس القاعدة |
| `file` base64 حتى 30720 بايت، فارغ مرفوض، حفظ inbox بموافقة | `FileMessage`+`Attachment` (content + content_base64_legacy) | حدّ وحجم مطابق مفروضان في `validate_envelope` |
| `approval` من وحدة التحكم/النافذة | `ApprovalRequest`/`ApprovalResponse` | nonce + commandHash + مهلة، رفض افتراضي |
| `result` done/rejected/failed/unsupported | `ResultMessage` + `ResultStatus` (+pending_approval) | data_json للشكل القديم + حقول مكتوبة النوع |
| نوع غير معروف → unsupported مسجلة | `Action::Unknown`/`RESULT_UNSUPPORTED` + `ErrorReport` | لا إسقاط صامت |
| `v` يجب أن تكون 1 | `Envelope.protocol_version` = 1 | يُرفض غيره |
| معرف قضية 64-bit (درس Int32) | `numeric_id uint64` + `message_id` UUID نصي | |
| مؤلف القضية/قائمة سماح المؤلف | `Envelope.author` + `Config.author_allowlist` | بلا حساسية حالة، على كل الأنواع |
| مرسل (دان/شريف/نافذة/نواة) | `Sender` enum | |
| نبض النافذة gui-heartbeat.json | `Heartbeat` | الحداثة بـ mtime كما القديم |
| — جديد (مواصفة ملزمة 2-4) | `Handshake`/`HandshakeAck` | device_id/name/os/public_key/fingerprint |
| — جديد | `ClipboardSync` + `ClipboardGuard` | sequence ضد حلقة الصدى |
| — جديد | `FileOffer`/`FileAccept`/`FileChunk`/`FileComplete`/`TransferResume` | 64KiB، resume offset، BLAKE3 لكل قطعة وللكل |
| — جديد | `PingMessage`/`Pong` (latency_ms) | |
| — جديد | `ErrorReport` + `ErrorCode` | رفض صلاحية/موافقة/سجن/بصمة… |
| اكتشاف/إقران | `DiscoveryMessage`/`PairingMessage` + mDNS `_danchannel._udp.local.` | TXT: name/os/fingerprint |

## الإجراءات (قائمة السماح)

| الإجراء | موافقة؟ | الجديد |
|---|---|---|
| ping | لا | `ACTION_PING` |
| list (≤500) | لا | `ACTION_LIST` + `max_results` |
| tree (عمق 4/أقصى 8، ≤500) | لا | `ACTION_TREE` + `depth` |
| find (نمط اسم فقط، ≤500) | لا | `ACTION_FIND` + `pattern` |
| hash (SHA-256 قديمًا) | لا | `ACTION_HASH`؛ النواة BLAKE3؛ حقل `sha256_hex` موجود في proto للتوافق لكنه **غير محسوب** (لا تبعية sha2 مسموحة) — مؤجل صراحة |
| diskfree | لا | `ACTION_DISKFREE` + حقول مساحة في النتيجة |
| read-text (نصي فقط، ≤64KB، قصّ مع تنبيه) | نعم | `ACTION_READ_TEXT` + `truncated` |
| copy (لا كتابة فوق موجود) | نعم | `ACTION_COPY` source/destination |
| move (لا فوق موجود، لا مجلد العمل) | نعم | `ACTION_MOVE` |
| delete (recursive صريحة) | نعم | `ACTION_DELETE` + `recursive` |
| zip (.zip، غير موجودة، لا داخل المصدر) | نعم | `ACTION_ZIP` |
| استلام file إلى inbox | نعم | `ACTION_FILE_RECEIVE` |

## الحالات الحدّية والأمان

| القديم | الجديد |
|---|---|
| سجن مسارات: `..`، مطلق خارجي، شقيق ببادئة مشتركة، junction/symlink، `*?`، ADS بنقطتين | `validate_path_jail`: تطبيع معجمي + فحص مكونات + symlink/reparse (cfg windows) |
| مسارات طويلة/مختلطة عربي-إنجليزي | سلاسل UTF-8 كما هي، اختبار >260 حرفًا في FileOffer |
| تنقية اسم المرفق: مسار/ADS/`<>"\|?*`/تحكم/bidi/`..`/ذيل نقطة/محجوز CON..COM9/100 حرف | `sanitize_file_name` بنفس القواعد + اختبارات |
| موافقة: nonce GUID، commandHash، مهلة 120ث، مطابقة حساسة للحالة، مفقود=رفض، قصّ عرض 4000 والبصمة تغطي الكل | `approval_accepted` + `command_hash` (BLAKE3 بدل SHA-256، نفس الربط) + `args_truncated` |
| زر رفض افتراضي، موافقة بعد 900ms، بطاقة واحدة | دلالات الرفض الافتراضي في البروتوكول/النواة؛ سلوك البطاقة في النافذة (خارج النواة) |
| حالة ذرية، seen قبل التنفيذ، لا إعادة تنفيذ حساس | خارج نطاق Phase 1 (لا صندوق GitHub بعد) — موثّق كحدّ |
| توكن DPAPI، لا يدخل ملفات مصافحة | لا توكن في النواة الجديدة؛ هوية ed25519 محلية 0600/ACL |
| ETag/Retry-After استطلاع النافذة | سلوك عرض نافذة، خارج النواة |
| إطار شبكي | 4 بايت BE طول + حدّ أقصى 2MiB قبل التخصيص |
| ملفات كبيرة | بثّ 64KiB، لا تحميل كامل، resume، BLAKE3 قطعة+كل |

## حدود Phase 1 بصدق (بعد مراجعة FAIL fixable)
- منفّذ ومختبَر: canonical hash بطول مسبق (لا تصادم حدود)، file-receive
  hash يربط محتوى+اسم+حجم، استئناف يتحقق من بصمة بادئة الوجهة ويرفض
  التالفة، تحقق File صارم (حجم/قاعدة64/حدّ)، قصّ ملخص موافقة 4000،
  قائمة امتدادات read-text، حدود depth/max_results، حداثة heartbeat،
  inbox بلا كتابة فوق موجود، workdir ≠ مجلد السكريبت، daemon بقائمة
  مؤلف + بصمة مقترنة + Pong/ErrorReport + سقف اتصالات وتصريف رشيق،
  قياس RAM للـdaemon الفعلي (runtime+listener) في CI.
- مؤجل صراحة (حقل/إعداد فقط، لا ادعاء حي): تنفيذ إجراءات الملفات
  فعليًا، TLS حي على الشبكة (إعدادات rustls فقط، لا شهادات بعد)،
  mDNS/IPC اختياريان بعلم `--mdns`/وحدة مكتبة لا مدمجان افتراضيًا،
  `sha256_hex` غير محسوب، حالة seen الذرية/صندوق GitHub.
- قياس RAM/البناء على Windows+Linux من CI فقط (لا cargo محليًا).
