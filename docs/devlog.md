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

## F1 — Alım hattı (devam ediyor, 2026-12-20)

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
Handler henüz yazılmadığı için worker `NotImplementedException` alıyor; işlemci mesajı abandon edip yeniden teslim ediyor.

**Sırada:** `FeedbackMessageHandler`'ı geliştiriciyle birlikte yazmak, ardından integration testler.

**Bilinen riskler (F1, 2026-12-22):**
- Abandon'da backoff yok; tekrar denemeler anında tükenir. SQL için EF retry (Aspire varsayılanı) karşılıyor; LLM hataları için F2'de karar gerek.
- Mesaj süresi dolunca `DeadLetteringOnMessageExpiration` kapalıysa iz bırakmadan silinir.
- `Idempotency-Key` opsiyonel; göndermeyen istemcinin tekrar denemesi mükerrer kayıt üretir.
- LLM çağrısı lock yenileme süresini (5 dk) aşarsa mesaj tekrar gelir (PK yakalar, ama LLM maliyeti boşa gider).
- DLQ izlenmiyor; F4'te alarm, F6'da Copilot aracı.
- Sıra garantisi yok; zaman `ReceivedAt`'ten okunur.

**Karar — Azure SQL'de kalındı (2026-12-22):** Postgres değerlendirildi. insighthub'ın sunucusu 12 aylık
750 saat kotasını tek başına dolduruyor; ikinci sunucu ücretli olur. Azure SQL ücretsiz teklifi abonelik boyunca geçerli.
F4 için not: serverless veritabanı açık kaldığı sürece en az 0,5 vCore faturalanır; health check gibi periyodik
bağlantılar auto-pause'u engellerse aylık kota birkaç günde biter. Kota dolunca "durdur" seçeneği seçilmeli.
