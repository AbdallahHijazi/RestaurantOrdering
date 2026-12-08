# نشر RestaurantOrdering

## الخادم والترخيص

استخدم خادم Linux x86-64 مدعوماً من Docker وSQL Server. نقطة بداية للاختبار هي 4 vCPU و8 GB RAM و80 GB SSD. ابدأ بتقدير 8 vCPU و16 GB ومئتي GB SSD لخادم تجاري واحد، ثم اضبطها وفق نتائج الحمل ونمو البيانات. خصص مساحة مستقلة للنسخ الاحتياطية خارج الخادم، وإنذاراً قبل امتلاء الأقراص. توصي Microsoft بذاكرة حدّها الأدنى 2 GB لبدء محرك SQL Server نفسه.

اختر SQL Server Express فقط عندما يناسب حد 10 GB لكل قاعدة وقيود موارد الإصدار. عند تجاوز السعة، استخدم Standard مرخصاً أو SQL Server مداراً مؤهلاً. Developer وEvaluation لبيئات الاختبار حسب شروط Microsoft. راجع ترخيص SQL Server قبل طلب عرض السعر أو تثبيت الإصدار على السيرفر.

- [متطلبات SQL Server على Linux](https://learn.microsoft.com/sql/linux/sql-server-linux-setup)
- [إصدارات SQL Server 2022 على Linux](https://learn.microsoft.com/sql/linux/sql-server-linux-editions-and-components-2022)
- [دليل الترخيص من Microsoft](https://download.microsoft.com/download/9/3/d/93d32de6-f268-45ed-ba25-2f9a6756b6af/SQL_Server_2022_Licensing_guide.pdf)

## التجهيز

ثبّت Docker Engine وإضافة Docker Compose من مستودع Docker الرسمي. اجعل حساب تشغيل النشر حساباً موثوقاً لأن صلاحية Docker تمنح وصولاً مكافئاً لصلاحيات إدارة الخادم. تحقّق من جاهزية الخادم:

```sh
docker version
docker compose version
sudo install -d -m 0700 /srv/restaurant-ordering /srv/backup/restaurant-ordering
sudo install -d -m 0750 /srv/restaurant-ordering/secrets /srv/restaurant-ordering/tls
```

ضع نسخة الإصدار المعتمد في checkout مستقل، واحفظ نسخة معدّلة من deploy/production.env.example خارج المستودع باسم production.env. يحدد DEPLOY_SETTINGS_FILE ملف JSON الخارجي غير السري للتسعير وحدود النماذج وتفاصيل التشغيل، ويمكن البدء من deploy/production-settings.example.json. عيّن RELEASE_TAG إلى معرف الإصدار واحفظ البصمات الفعلية للصور قبل الترقية. يربط Compose المنافذ بـ127.0.0.1 افتراضياً. بعد الموافقة على الإتاحة والنجاح في الاختبار، عيّن BIND_ADDRESS ومنافذ 80 و443، واسمح بها في جدار الحماية. لا تفتح 1433 أو منافذ التطبيقات.

اضبط أربعة سجلات DNS تراها البوابة على أنها RESTAURANT_HOST وRESTAURANT_ADMIN_HOST وPLATFORM_HOST وAPI_HOST. يتطلب دخول إدارة المطاعم شهادة عميل مستقلة على RESTAURANT_ADMIN_HOST، وتعيد البوابة توجيه مسارات تسجيل الدخول والإدارة العامة إلى ذلك الأصل. القائمة العامة هي https://<restaurant-host>/r/<slug>/menu وتعمل مع توليد QR من أصل واجهة المطاعم. أبقِ إعادة التوجيه للدومين القديم عندما تكون هناك رموز منشورة. يستخدم المتصفح /api و/uploads على أصله نفسه. خصص شهادة TLS من جهة إصدار عامة لكل الأسماء أو شهادة متعددة الأسماء. يمكن استخدام DNS-01 قبل فتح المنفذ العام. ضع fullchain.pem وprivkey.pem في TLS_DIRECTORY وجدّدها خارج الحاوية ثم تحقّق من nginx قبل إعادة تحميله.

## الأسرار وفصل الوصول

أنشئ الملفات التالية بإذن قراءة محدود للمستخدم الفعلي داخل الحاوية. تأكد من ملكية الملفات وصلاحياتها وأرقام UID للصورة المثبّتة قبل الرفع. لا تضف مفتاح سلطة شهادات العملاء أو مفتاح جهاز الإدارة إلى مجلد TLS_DIRECTORY.

| الملف | المحتوى |
| --- | --- |
| sql_sa_password | كلمة مرور مشغّل SQL |
| restaurant_connection | اتصال مشفّر بقاعدة RestaurantOrdering بحساب تشغيل مخصص |
| platform_connection | اتصال مشفّر بقاعدة RestaurantOrderingPlatform بحساب تشغيل مستقل |
| migration_restaurant_connection | اعتماد نشر مؤقت يملك صلاحيات ترقية قاعدة المطاعم |
| migration_platform_connection | اعتماد نشر مؤقت يملك صلاحيات ترقية قاعدة المنصة |
| restaurant_signing_key | 32 بايت عشوائية على الأقل بترميز Base64 |
| platform_signing_key | مفتاح مستقل عشوائي بطول 32 بايت على الأقل بترميز Base64 |

استخدم حساباً منفصلاً لكل قاعدة بأدوار db_datareader وdb_datawriter داخل قاعدته. حسابا الخرائط اليومية لا يحتاجان صلاحية إنشاء قاعدة. استخدم SQL Server مع شهادة موثوقة واتصال Encrypt=True وTrustServerCertificate=False في الإنتاج. خزّن أسرار المهاجرة منفصلة عن حسابات التشغيل. نسخة SQL المحلية بغير شهادة يمكن اختبارها حصراً عبر TrustServerCertificate=True على شبكة الاختبار المعزولة. احمِ مجلد مفاتيح Data Protection ونسخه الاحتياطية ومجلد المرفقات بإذن ملفات مناسب وتشفير وحدة التخزين.

أصدر شهادة عميل منفردة لكل جهاز إداري ومن سلطة مخصصة للمنصة. ضع الشهادة العامة لسلطة إدارة المنصة في admin-client-ca.crt وCRL صالحة في admin-client-ca.crl. جهّز سلطة عملاء إدارة المطاعم المنفصلة في restaurant-client-ca.crt وrestaurant-client-ca.crl. يحتفظ المشغّل بمفاتيح الأجهزة في مخازن محمية وتُلغى الشهادة فور فقدان جهاز، ثم تُحدَّث CRL ويعاد تحميل Nginx. تتطلب بوابة المنصة إثبات حيازة مفتاح الجهاز ثم تسجيل الدخول بكلمة مرور التطبيق. لا تشارك شهادات الأجهزة أو مفاتيحها بين المشغّلين. النشر الحالي لا يضيف TOTP داخل التطبيق.

## النشر

```sh
export DEPLOY_ENV=/srv/restaurant-ordering/production.env
sh deploy/compose.sh config --quiet
sh deploy/compose.sh build backend restaurant-web platform-admin
sh deploy/compose.sh up -d --wait sql
sh deploy/compose.sh run --rm --no-deps migrate
# أنشئ حسابَي تشغيل SQL داخل قاعدتيهما ثم ابدأ الخدمات.
sh deploy/compose.sh up -d --wait backend restaurant-web platform-admin gateway
sh deploy/status.sh
```

في قاعدة قائمة، خذ نسخة واختبر استعادتها أولاً وأوقف الخدمات الكاتبة أثناء الترقية. شغّل migrate مرة واحدة صراحةً مع قاعدتين مخصصتين. لا تشغّل أكثر من مهاجرة بالتزامن. طبّق ترقية كلتا القاعدتين قبل فتح الدخول. عند فشل إحداهما تظل البوابة في وضع الصيانة حتى التحقق من إعادة التنفيذ أو الاستعادة. الصور والمرفقات ومفاتيح Data Protection تبقى في وحدات التخزين بين عمليات إعادة الإنشاء.

هيّئ أول مالك بعد نجاح قاعدة المنصة. مرّر بياناته من جلسة مشغّل خاصة عبر متغيرات بيئة مؤقتة ثم امسحها. واجهة التهيئة متاحة عبر الحاوية فقط وتتوقف عند وجود مالك سابق.

```sh
read -r -p 'Owner email: ' PLATFORM_BOOTSTRAP_EMAIL
read -r -s -p 'Owner password: ' PLATFORM_BOOTSTRAP_PASSWORD
export PLATFORM_BOOTSTRAP_EMAIL PLATFORM_BOOTSTRAP_PASSWORD
sh deploy/compose.sh exec -T -e PLATFORM_BOOTSTRAP_EMAIL -e PLATFORM_BOOTSTRAP_PASSWORD backend dotnet RestaurantOrdering.Api.dll --bootstrap-platform-owner
unset PLATFORM_BOOTSTRAP_EMAIL PLATFORM_BOOTSTRAP_PASSWORD
```

نفّذ أمر bootstrap من Bash بدون set -x. أبقِ الإتاحة مرتبطة بشهادة المشغّل. تحقق من رفض دخول المنصة بلا شهادة العميل ومن صلاحيات الحساب، وأن المطاعم تعمل بلا شهادة عميل.

## الإعداد التجاري وAI

فعّل COMMERCIAL_ENABLED فقط بعد اعتماد المهاجرة. المطاعم القائمة تظل ضمن سياسة الانتقال حتى إدراجها صراحةً وربطها بالاشتراك. حصر التسجيل في المنصة يلغي التسجيل الذاتي العام في إعداد النشر هذا. تبقى الوظائف القديمة للقراءة حيث تسمح الصلاحيات.

اترك TRANSLATION_PROVIDER=NoOp وTRANSLATION_WORKER_ENABLED=false في بيئة الاختبار. عند اعتماد خدمة مدفوعة، يتطلب النشر OpenAI مع AI Budget Enforced والتغطية التجارية. احفظ مفتاح OpenAI خارج المستودع باسم openai_api_key، وأضف compose.openai.yaml عبر ‎-f إلى أمر Compose بعد الاعتماد. يمنع النشر المدفوع للمطاعم غير المدرجة حتى تُربط باشتراك مؤهل. اضبط العملة والتسعير المعتمد وحدود النموذج الدقيقة ومعدلات التحويل. راجع نطاق الميزانية العام والافتراضي وسياسات المطاعم على نسخة اختبار. كتابة ميزانيات المطاعم والتسويات متاحة في Platform Admin. يحجب إعداد النشر كتابة المسارات المالية القديمة. استخدم أمر الإعداد أدناه للحدود العامة والافتراضية قبل فتح الإنفاق. لا تستخدم Azure Translator المدفوع مع هذا الإعداد التجاري.

### ضبط حدود AI العامة قبل تفعيل العامل

شغّل الأمر من جلسة Bash خاصة على خادم النشر. يتطلب اعتماد PlatformOwner فعالاً ويسجل العملية بهويته. عيّن JSON السياسة الموافق عليها في AI_BASELINE_POLICY. الحقول هي scope بقيمة 1 للنطاق العام أو 2 لافتراضي المطاعم، وperiod في أول يوم من الشهر بالتوقيت العالمي، وlimits الذي يضم mode والحدود المعتمدة، وreason. أبق العامل متوقفاً حتى اكتمال الإعداد والتحقق من الميزانية.

```sh
read -r -p 'Platform Owner email: ' AI_BASELINE_OWNER_EMAIL
read -r -s -p 'Platform Owner password: ' AI_BASELINE_OWNER_PASSWORD
export AI_BASELINE_OWNER_EMAIL AI_BASELINE_OWNER_PASSWORD AI_BASELINE_POLICY
sh deploy/compose.sh exec -T -e AI_BASELINE_OWNER_EMAIL -e AI_BASELINE_OWNER_PASSWORD -e AI_BASELINE_POLICY backend dotnet RestaurantOrdering.Api.dll --set-deployment-ai-baseline
unset AI_BASELINE_OWNER_EMAIL AI_BASELINE_OWNER_PASSWORD AI_BASELINE_POLICY
```

## النسخ والاستعادة والرجوع

نفّذ النسخ في نافذة صيانة قصيرة أو مع ضمان اتساق تغييرات التطبيق والمرفقات. يقوم backup.sh بنسخ القاعدتين وإجراء VERIFYONLY مع checksum وحزم المرفقات ومفاتيح Data Protection وإنتاج SHA256SUMS. ضع نسخاً مشفرة خارج الخادم وتحقق من cron والاحتفاظ وحداثة آخر نسخة. راجع backup.cron.example وحدد قناة مراقبة للتنبيه عند غياب حزمة جديدة.

```sh
sh deploy/backup.sh /srv/backup/restaurant-ordering/backup-20261206T000000Z
sh deploy/restore-verify.sh /srv/backup/restaurant-ordering/backup-20261206T000000Z
```

تستعيد restore-verify.sh إلى أسماء RestoreCheck مستقلة وتنفذ DBCC CHECKDB. استخدم بيئة الاستعادة المعزولة لاسترجاع المرفقات ومفاتيحها واختبار تسجيل الدخول وطلب تجريبي، وافصل قواعد التحقق عن الخدمة. احتفظ بالإصدار السابق وملف بيئته وبنسخة سابقة للمهاجرة. عند فشل تشغيل مع مخطط متوافق أعد تشغيل الصور السابقة. عند عدم توافق المخطط استعد النسخة السابقة إلى قواعد جديدة ووجّه نسخة التطبيق السابقة إليها بعد تحقق مستقل. لا تستخدم down -v أو استعادة مع REPLACE على قواعد الخدمة.

## قبل أول عميل

- تحقق من TLS ومصادقة الجهاز، والمضيفين الأربعة، وفصل JWT، وأصل CORS، وحجب Swagger والتسجيل الذاتي.
- تحقق من /health/ready من مسار API المصرح به ومن تنبيهات التوفر ومساحة القرص والنسخ.
- اختبر الرحلة التجارية والصفحات المحمية وQR والمرفقات قبل وبعد إعادة التشغيل. اقرأ حدود SQL وتحقق من صلاحيات المستخدمين.
- دوّن نتائج الحمل وحالة تحديث الصور وتدقيق NuGet وnpm قبل نشر نفس بصمات الإصدار.

### عزل بناء Angular

يبقى `tar@7.5.24` في اعتماديات البناء. يتطلب إصلاح [GHSA-7c32-79xj-j3jp](https://github.com/advisories/GHSA-7c32-79xj-j3jp) الإصدار `8.0.2` على الأقل، بينما تطلب أدوات البناء الحالية سلسلة `7.x`. راقب تحديث الأدوات الأم وأعد تدقيق الشجرة الكاملة قبل كل إصدار.

ابنِ من مصدر وملف قفل مراجعَين على عامل بناء مؤقت ومعزول عن خادم الإنتاج، دون مفاتيح النشر أو قواعد البيانات أو تمرير Docker socket إلى خطوات البناء. يرفض Dockerfile مصادر npm خارج السجل المعتمد أو الحزم التي تفتقد بصمة SHA-512، ويثبّت الحزم بمستخدم غير جذري دون سكربتات التثبيت، ثم يبني Angular بلا شبكة. تنتقل ملفات الواجهة الثابتة فقط إلى صورة Nginx النهائية. يظل فك أرشيفات npm أثناء التثبيت سطح تعرّض، وقد يؤثر ملف قفل أو أرشيف غير موثوق على سلامة البناء أو توفره. هذه الإجراءات تحدّ من الأثر، وتظل النشرة مفتوحة.
