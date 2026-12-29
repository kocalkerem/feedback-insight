# Devlog

## F0 — İskelet (2026-12-12)

**Eklenenler:** `global.json`, `FeedbackInsight.slnx`, Aspire AppHost + ServiceDefaults, dört boş servis
(Ingest.Api, Llm.Gateway, Classifier.Worker, Insights.Web), xUnit v3 + `Aspire.Hosting.Testing` test projesi,
GitHub Actions CI, `CLAUDE.md`, `docs/`.

**Kararlar:**
- Aspire 17'de `AddProject<TProject>` eskidi; projeler `AddDotnetProject(name, path)` ile yol üzerinden ekleniyor.
  Bu yüzden AppHost'ta servis `ProjectReference`'ı ve `Projects.*` tipleri yok.
- Kaynak adları `ResourceNames` sınıfında; test projesi AppHost'u da bu tip üzerinden buluyor
  (`DistributedApplicationTestingBuilder.CreateAsync(typeof(ResourceNames))`).
- .NET 10 SDK'da `dotnet test` VSTest modunu xUnit v3 ile desteklemiyor; `global.json`'a
  `"test": { "runner": "Microsoft.Testing.Platform" }` eklendi. Komut: `dotnet test --solution FeedbackInsight.slnx`.
- AppHost'un `http` profiline `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true` eklendi; şablonda eksikti ve profil açılışta hata veriyordu.
- Health endpoint'leri (`/health`, `/alive`) şablon gereği yalnız Development'ta açık; AKS probe'ları için F5'te ele alınacak.

**CI düzeltmesi:** İlk CI çalışmasında 4 test de `StartAsync`'te 2 dk zaman aşımına düştü. Sebep: GitHub runner'da
dev sertifikası güvenilir değil; Aspire health check'i `https` endpoint'ine gidip `UntrustedRoot` aldı, `llm-gateway`
hiç healthy olmadı, `WaitFor` zinciri takıldı. Health check'ler `endpointName: "http"` ile http'ye bağlandı.
İkinci CI çalışmasında `insights-web` yine `UntrustedRoot` verdi: Blazor şablonundaki `UseHttpsRedirection`
http `/health` isteğini 307 ile https'e yönlendiriyordu. Satır kaldırıldı (TLS ingress'te sonlanacak); test artık
yönlendirmeyi takip etmeyen bir client ile 200 bekliyor, değişiklikten önce yerelde 307 ile kırıldığı görüldü.
Testler tek bir AppHost'u paylaşan `AppHostFixture`'a geçti (yerelde 1 dk 38 sn → 27 sn).

**Takılınanlar:** C diski doldu; proje `D:\feedback-insight`'a, NuGet önbelleği `D:\nuget\packages`'a
(kullanıcı düzeyinde `NUGET_PACKAGES`) taşındı.

**Doğrulama:** build temiz (0 uyarı); 4 integration test geçti (3 HTTP servis sağlıklı + worker Running).

## Karar — insighthub ile ayrı AKS cluster'ları (2026-12-20)

İki projede de AKS + KEDA + k6 planlı (insighthub Adım 9, burada F4–F5). Ortak cluster değerlendirildi; reddedildi.
- **Ortak cluster'ın bedeli:** insighthub Adım 7'de VNet peering + paylaşılan private DNS, Adım 9'un bu projenin F4'üne
  bağımlı hale gelmesi, iki projenin planının değişmesi.
- **Ayrı cluster'ın bedeli:** projeler sırayla çalışıldığı ve kullanılmayan cluster `az aks stop` ile durdurulduğu için
  aylık birkaç dolar fark; asıl risk açık unutmak (resource group başına budget alert ile karşılanır).
- **Karar:** her proje kendi cluster'ını kurar; planlar değişmez.

## F1 — Alım hattı (2026-12-20 → 2026-12-24, tamamlandı)

**Eklenenler:** `Contracts` (mesaj `FeedbackReceived`, `QueueNames`), `Data` (`Feedback` entity, `FeedbackDbContext`,
`InitialCreate` migration), `MigrationService` (şemayı kurup çıkar). AppHost'a Service Bus emulator + `feedback-received`
kuyruğu (`MaxDeliveryCount = 5`) ve SQL Server (`WithDataVolume`, testlerde kapalı) eklendi. Ingest.Api'de
`POST /api/feedback` (doğrulama, 202). Worker'da `ServiceBusProcessor` iskeleti ve sahte sınıflandırıcı (`fake-v1`).

**Kararlar:**
- API yalnızca kuyruğa yazar; kaydı worker yazar (dual write yok; kayıt işlenene kadar görünmez).
- Basic tier'da duplicate detection yok: isteğe bağlı `Idempotency-Key` (GUID) kayıt kimliği olur, PK mükerreri engeller.
- PK nonclustered, clustered index `ReceivedAt` üzerinde: SQL Server `uniqueidentifier`'ı son byte'larından sıralar,
  UUID v7 clustered key olsa sayfaları parçalardı.
- Migration'ı ayrı bir servis uygular, worker `WaitForCompletion` ile bekler (AKS'te karşılığı bir Job).
- `Microsoft.Bcl.Cryptography` 10.0.16'ya sabitlendi (AppHost, Data): `Microsoft.Data.SqlClient` 7.1.1 açıklı 10.0.15'i
  çekiyor (NU1903, GHSA-jhxf-6qff-p2jg). Aspire 17.0.2 de düzeltmiyor.

**Gözlenen:** Emulator, iki SQL container'ı ve migration ayağa kalktı; boş metin ve geçersiz anahtar 400, geçerli istek 202.

**Handler (2026-12-22):** `FeedbackMessageHandler` PeekLock + `AutoCompleteMessages = false` ile çalışır.
- Okunamayan gövde (JSON değil, boş, kimlik/metin/kaynak eksik, uzunluk aşımı) tekrar denenmeden `InvalidBody` nedeniyle DLQ'ya gider.
- Mükerrer PK (SQL 2627/2601) yakalanır, mesaj complete edilir; diğer hatalar abandon → yeniden teslim → 5. denemede DLQ.
- `catch` yalnız mükerrer anahtarda; ölçülen throw/catch maliyeti ~1,5 µs, DB gidiş-dönüşünün (~1 ms) yanında önemsiz.
- `DeadLetteringOnMessageExpiration = true`: süresi dolan mesaj silinmez, `TTLExpiredException` nedeniyle DLQ'ya gider (emulator'de doğrulandı).

**Retry katmanları:** Service Bus abandon (anında, backoff yok) · lock süresi dolması (1 dk sonra tekrar) · EF
`EnableRetryOnFailure` (Aspire varsayılanı, yalnız geçici SQL hataları) · `ServiceBusRetryOptions` (ağ işlemleri, üstel).
Katmanlar birbirini çarpar; F2'de LLM çağrısı eklenince retry fırtınasına dikkat.

**Doğrulama:**
- Elle: 4 POST (ikisi aynı `Idempotency-Key`) → SQL'de 3 satır, sınıflandırma doğru. Kuyruğa doğrudan atılan bozuk
  mesajlar `InvalidBody` nedeniyle DLQ'da, teslim sayısı 0.
- Emulator kuyruk değerleri: `DefaultMessageTimeToLive` 1 sa (emulator varsayılanı), `LockDuration` 1 dk, `MaxDeliveryCount` 5.
- Testler: 12/12 geçti (~1 dk 20 sn). Uçtan uca iki test (sınıflandırılıp kaydedilme, tekrar eden anahtarla tek satır) handler
  stub'a geri alınınca 60 sn zaman aşımıyla kırıldı. Gövde okuma kuralları için unit testler eklendi.
- Testler tek AppHost'u `[Collection]` ile paylaşıyor (iki fixture'la 1 dk 38 sn idi); SQL testlerde volume'süz.
- CI'da container'larla henüz çalışmadı (runner ~1,9 GB image çekecek).

**Paket sabitlemeleri:**
- `Microsoft.Bcl.Cryptography` 10.0.16 (AppHost, Data): `Microsoft.Data.SqlClient` 7.1.1 açıklı 10.0.15'i çekiyor (GHSA-jhxf-6qff-p2jg).
  Geliştiriciye sorulmadan eklendi; sonradan kalması onaylandı.
- `YamlDotNet` 18.1.2 (AppHost): Aspire'ın çektiği `KubernetesClient` 19.0.2 açıklı 18.1.0'ı çekiyor (GHSA-r5w3-c3gf-w53h). Onaylı.
- Kural (2026-12-22): güvenlik açıkları yalnız bildirilir; bağımlı paket uyumu öncelikli, sabitleme/yükseltme onaysız yapılmaz.

**Takılınanlar:** Docker Desktop iki kez kapalıydı (Resource Saver olabilir); testler "container runtime unhealthy" ile düştü,
yeniden başlatınca geçti. Emulator image'ında `sh` yok; config `docker cp` ile okundu.

**F2'ye taşınanlar:** abandon için backoff kararı (DeliveryCount'a göre gecikme ya da zamanlanmış yeniden gönderim);
mükerrer kontrolünü LLM çağrısından önceye almak; circuit breaker; uzun LLM çağrısı ve lock yenileme.
**F4/F5'e taşınanlar:** kuyruk TTL'ini Bicep'te açıkça vermek; DLQ alarmı; `terminationGracePeriodSeconds`; SQL auto-pause.

**Bilinen riskler (F1, 2026-12-22):**
- Abandon'da backoff yok; tekrar denemeler anında tükenir. SQL için EF retry (Aspire varsayılanı) karşılıyor; LLM hataları için F2'de karar gerek.
- ~~Mesaj süresi dolunca `DeadLetteringOnMessageExpiration` kapalıysa iz bırakmadan silinir.~~ Çözüldü: ayar açık, DLQ'ya gidiyor.
- `Idempotency-Key` opsiyonel; göndermeyen istemcinin tekrar denemesi mükerrer kayıt üretir.
- LLM çağrısı lock yenileme süresini (5 dk) aşarsa mesaj tekrar gelir (PK yakalar, ama LLM maliyeti boşa gider).
- DLQ izlenmiyor; F4'te alarm, F6'da Copilot aracı.
- Sıra garantisi yok; zaman `ReceivedAt`'ten okunur.

**Karar — Azure SQL'de kalındı (2026-12-22):** Postgres değerlendirildi. insighthub'ın sunucusu 12 aylık
750 saat kotasını tek başına dolduruyor; ikinci sunucu ücretli olur. Azure SQL ücretsiz teklifi abonelik boyunca geçerli.
F4 için not: serverless veritabanı açık kaldığı sürece en az 0,5 vCore faturalanır; health check gibi periyodik
bağlantılar auto-pause'u engellerse aylık kota birkaç günde biter. Kota dolunca "durdur" seçeneği seçilmeli.

## F2 — LLM Gateway (2026-12-24)

**Eklenenler:** `Llm.Gateway` (YARP, `/openai/{**}` → Azure OpenAI v1 API), `Llm.Stub` (OpenAI uyumlu sahte model;
F1'in anahtar kelime kuralları buraya taşındı), AppHost'a Redis. Worker'da `LlmFeedbackClassifier` (`IChatClient`,
JSON şema çıktı); `FakeFeedbackClassifier` silindi. Paketler (onaylı): `Yarp.ReverseProxy` 2.3.0,
`Aspire.StackExchange.Redis` / `Aspire.Hosting.Redis` 17.0.1, `Azure.Identity` 1.21.0, `Microsoft.Extensions.AI.OpenAI` 11.1.0.

**Kararlar:**
- Worker'da anahtar yok: gateway gelen `api-key`/`Authorization`'ı siler, `DefaultAzureCredential` token'ını ekler.
  Token önbellekte (bitişe 5 dk kalana kadar); `AzureCliCredential` her çağrıda `az` süreci açıyor.
- Rate limit: `X-Client-Id` başına 1 dk sabit pencere, Redis `INCR` + `EXPIRE` (ek paket yok); aşımda 429 + `Retry-After`.
  Sayaç Redis'te: gateway N replika olduğunda in-memory sayaç her pod'da ayrı sayardı.
- Cache: anahtar = SHA-256(method + path + gövde), yalnız 200 yanıtlar, TTL 24 sa. Rate limit cache'ten önce: HIT de kotadan düşer.
- Redis erişilemezse gateway "fail open": limit ve cache atlanır, istek geçer (uyarı loglanır).
- Upstream'e `Accept-Encoding` gönderilmiyor: cache'teki baytlar ve `usage` okuma sıkıştırma çözmeden çalışsın.
- Worker'da retry tek katman: OpenAI SDK'nın kendi retry'ı kapalı (`maxRetries: 0`), HttpClient resilience handler kalıyor;
  deneme timeout'u 10 sn → 60 sn, toplam 3 dk (circuit breaker örnekleme süresi denemenin en az 2 katı olmak zorunda).
  Bu süreler 2026-12-27'ye kadar devrede değildi; aşağıdaki "Arızada kuyruğu durdurma" bölümüne bak.
- Mükerrer kontrolü LLM çağrısından önce (`AnyAsync`); PK yakalama yarış durumu için duruyor.
- Testler ve CI stub ile (`FeedbackInsight:FakeLlm=true`); yerelde `dotnet run` insighthub'ın `oai-insighthub-dev01` /
  `gpt-5.4-nano` kaynağına gider (yeni kaynak yok, TPM kotası ortak). PII maskeleme F3'e bırakıldı.

**Takılınan:** İlk Azure denemesinde 400 `Tenant provided in token does not match resource token`.
`DefaultAzureCredential` zincirinde `VisualStudioCredential`, `az login`'den önce geliyor ve VS başka tenant'ta açık.
insighthub'daki çözüm uygulandı: `ExcludeVisualStudioCredential = true`. O sırada gönderilen 4 mesaj 5 denemeyi
saniyeler içinde tüketip DLQ'ya gitti (abandon'da backoff yok riski gözlendi).

**Doğrulama:**
- Testler 32/32 (~1 dk 15 sn). Yeni: cache HIT, 429 + `Retry-After` (integration); cache anahtarı, `usage` okuma,
  pencere hesabı, token önbelleği, model cevabı okuma (unit). İki gateway testi middleware'ler çıkarılınca kırıldı.
- Elle (Azure): 4 geri bildirim `llm-gpt-5.4-nano-v1` ile sınıflandı (Türkçe dahil), API → satır ~5 sn.
  Gateway'e aynı istek iki kez: MISS 839 ms, HIT 10 ms. `X-Client-Id` yok → 400. Redis'te `llmcache:*` ve `ratelimit:*`
  anahtarları, dashboard'da `llm.tokens` (client, model, kind) görüldü.
- Aynı metinli iki mesaj paralel işlendiği için ikisi de MISS oldu: cache yalnız ardışık tekrarda kazandırır.
- Trace: ilk denemede API isteği ve worker'ın DB çağrıları ayrı trace'lerdi, Service Bus span'i yoktu (F1'in
  "trace görünüyor" maddesi karşılanmıyordu). Sebep: Azure SDK'nın Service Bus span'leri deneysel ve
  `Azure.Experimental.EnableActivitySource` anahtarı olmadan üretilmiyor; Aspire de bu anahtara bakıyor.
  Ingest.Api ve Worker csproj'una `RuntimeHostConfigurationOption` olarak eklendi (env değişkeni yerine: AKS'te de geçerli).
  Sonra tek geri bildirim tek trace oldu: ingest-api → classifier-worker → feedbackdb → llm-gateway → redis → llm-stub (2,08 sn).
  Worker'da elle span gerekmedi; işleme span'i mesajdaki `Diagnostic-Id`'den devam ediyor.

**Bilinen riskler (F2):**
- `X-Client-Id` doğrulanmıyor; isteyen başka bir istemci gibi görünebilir. Token ile doğrulama F5'te, ağ izolasyonu F4/F5'te.
- Streaming (`stream: true`) desteklenmiyor: cache middleware yanıtı tamamen bellekte tamponluyor.
- ~~Abandon'da backoff yok; LLM hatası alan mesaj hemen tekrar gelir.~~ Çözüldü (2026-12-27): worker LLM veya SQL arızasında mesaj almayı durduruyor.
- Model 200 ile geçersiz içerik dönerse cevap yine cache'lenir; tekrar gelen mesaj 24 sa boyunca aynı bozuk cevabı alır (koddan çıkarıldı, denenmedi).
  Bilerek böyle bırakıldı (2026-12-25): gerçek modelde görülmedi, worker geçersiz değeri zaten reddediyor. Görülürse ilk adım:
  izin verilen değerleri JSON şemasına kesin liste (enum) olarak koymak; şu an yalnız prompt'ta ve alan açıklamalarında yazıyor.

**Plan değişikliği (2026-12-24):** network policy opsiyonel F7'den çıkarıldı. Motor seçimi F4'te (cluster ayarı,
sonradan değiştirmek node yenilemesi gerektirebilir), kurallar F5 sonunda (servislerin kiminle konuştuğu belli olunca).
Gerekçe: ele geçirilmiş bir paket worker içinden dış ağa veri gönderebilir; pod çıkış trafiği varsayılan olarak açık.

Gateway'de istemci doğrulama F5'e eklendi: istemci adı `X-Client-Id` yerine doğrulanmış token'dan okunacak. Şimdi
yapılmadı, çünkü yerelde bütün servisler aynı `az login` kimliğini kullanıyor ve gateway onları ayırt edemez.

**Redis arızasında karar ve düzeltme (2026-12-24):** Redis cevap veremezse istek yine Azure'a gider (fail open onaylandı).
İlk kod yalnız `RedisException` yakalıyordu; `RedisTimeoutException` ise `TimeoutException`'dan türüyor, yani Redis yavaşlayınca
istek hata alıyordu. İki middleware de artık ikisini yakalıyor. `LlmGatewayRedisOutageTests`: 4 testin 2'si ("slow") eski kodda kırıldı,
düzeltmeden sonra 4'ü de geçti. Tüm testler 36/36 (~1 dk 35 sn, 2026-12-25).

**Rate limit algoritması (2026-12-25):** sabit pencerede kalındı. Bilinen zayıflık: dakika sınırında teorik olarak limitin iki katı
istek geçebilir. Bugün etkisi yok (worker aynı anda en fazla 4 mesaj işliyor). F5 yük testinde Azure'dan 429 görülürse
kayan pencere / token bucket yeniden değerlendirilir.

**Arızada kuyruğu durdurma (2026-12-27):** F1'den taşınan "abandon için backoff" kararı. İlke: worker işi bitiremeyecekse mesaj almaz;
ortak bir arıza mesajların 5 hakkını arka arkaya tüketmez. Worker önce mesaj almayı durdurur, sonra eldekileri bırakır, yoklar, düzelince devam eder.
- İlk mesajda durduran: LLM'e ulaşılamaması (bağlantı, timeout, açık devre, 401/403/408/429, 5xx) ve SQL'e ulaşılamaması
  (EF denemelerinin tükenmesi, bağlantı kopması, veritabanının açılamaması, oturum hatası).
- Art arda 3 *farklı* mesajda durduran: diğer bütün hatalar (LLM'in 400/404'ü, geçersiz model cevabı, beklenmeyen hata). Tek bozuk mesaj sistemi
  durdurmaz, kendi haklarını tüketip DLQ'ya gider.
- Yoklama hem SQL'i (gerçek tabloya sorgu) hem LLM'i (her seferinde farklı metin, yoksa cache cevaplar) dener: 15 sn, 30 sn, sonra her 1 dk.
  Devam edince hiç mesaj işlenemezse sonraki duruş daha uzun beklemeyle başlar.
- Her pod kendi karar verir. Buluttaki mesaj TTL'i 3 gün olacak (hafta sonu arızası); F4'te Bicep'te verilecek.
- Seçilmeyen: mesajı worker'da bekletmek (kilit yenileme ve deneme hakkı sınırına takılır).
- Bilinen sınırlar: her duruşta pod başına en fazla 4 mesaj 1 hak harcar; yoklama geçtiği halde işleme hep hata veriyorsa (ör. kod hatası) haklar
  yavaş da olsa biter. Durma kararı LLM istekleri askıda kalırsa en çok 3 dk, SQL'de EF denemeleri yüzünden ~1,5 dk sürer.

**Bu işte bulunan iki hata:**
- 60 sn / 3 dk ayarı `llm-gateway-standard` adına yazılmıştı, çalışan handler'ın adı ise `-standard` (ServiceDefaults'tan geliyor).
  Worker varsayılan 10 sn / 30 sn ile çalışıyordu. `ConfigureAll` ile düzeltildi; 12 sn süren cevap testi eski ayarla kırıldı.
- `StopProcessingAsync` iptal ettiği mesajı abandon etmiyor (log'da görüldü); mesaj kilit dolana kadar beklerdi. Handler artık açıkça bırakıyor,
  kapanışta da.

**Ölçüm ve test:** eski davranışta 503 dönen stub ile 4 mesaj 37–41 sn'de DLQ'ya düştü. Yeni testte arızaya yakalanan mesaj 1 hak, arıza sırasında
gelen 0 hak harcadı; düzelince ikisi de SQL'e yazıldı, DLQ boş kaldı. Aynı test eski davranışta kırıldı (1 yerine 4 teslim).
SQL testi veritabanını `OFFLINE` yapıp açar: arıza sırasında mesajlar kuyrukta serbest bekledi, açılınca kaydedildi; SQL kapsanmadan önceki kodda kırıldı.
Tüm testler 69/69 (5 dk; SQL testi EF denemelerini beklediği için uzun). Gerçek Azure arızasıyla denenmedi.

**Service Bus arızasında API (2026-12-27):** F1 kodunun eksiği; tekrar deneme kuralları uçtan uca incelenirken bulundu. API gönderimi süresiz
bekliyordu ve hata yakalanmadığı için istemci 500 alıyordu; geri bildirim hiçbir yere yazılmıyordu. Üç karar:
- İstemci en fazla 10 sn bekler (5 sn: kısa takılmada gereksiz hata; 30 sn: kullanıcı vazgeçer).
- Kuyruğa yazılamazsa `503` + `Retry-After: 30`. Seçilmeyen: 202 dönüp bellekte tutmak (API kapanırsa kayıp fark edilmez), outbox
  (API'yi SQL'e bağımlı yapar).
- `503` cevabı `feedbackId` taşır; istemci onu `Idempotency-Key` olarak geri yollarsa tek kayıt kalır. Anahtar isteğe bağlı kaldı.
  Worker'daki mükerrer kontrolü değişmedi.

Ölçümle değişen iki varsayım: (1) `TryTimeout` = 5 sn, 10 sn'ye iki deneme sığdırmıyor; takılan bağlantıda ikinci deneme 11,7. saniyede başladı.
(2) Gönderime verilen token bağlantı takılıyken geç duyuluyor (varsayılan 60 sn ayarında 30 sn sonra hâlâ bekliyordu). Sınırı `WaitAsync`
sağlıyor; `TryTimeout` = 5 sn yalnız vazgeçilen gönderimin arkada uzun süre asılı kalmaması için duruyor.
- Bilinen sınırlar: istemci tekrar göndermezse geri bildirim kaybolur; `503` cevabı istemciye ulaşmazsa ve kendi anahtarı yoksa mükerrer oluşabilir.
- API'de istemci doğrulama yok ve fazlara yazılmadı. F3 için kural: kimliği bilmek kaydı okuma yetkisi vermez.
- Test: `SubmitFeedbackQueueOutageTests` (8 test, containersız). İlk yazılan 6 testin 4'ü eski kodda kırıldı. Tüm testler 77/77 (5 dk 9 sn). Gerçek Service Bus arızasıyla denenmedi.
