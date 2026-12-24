# Feedback Insight — Proje Kuralları

Claude Code'un her oturumda okuduğu kural kitabı. Mimari kararların gerekçeleri `docs/adr/` altındadır.

---

## Proje nedir

AI destekli müşteri geri bildirim platformu. Geri bildirimler API ile alınır, kuyruğa düşer,
worker LLM Gateway üzerinden duygu / kategori / aciliyet sınıflandırması ve PII maskeleme yapar,
sonuçlar dashboard'da trend ve haftalık özet olarak görünür.

**Bu bir öğrenme projesidir.** Hedef: mimari, PO bakışı, network/sistem konfigürasyonu,
scale-out cluster (AKS) ve CI/CD deneyimi. Kardeş proje: `C:\Users\kerem\insighthub` (RAG).

**Geliştirici:** 18 yıllık .NET backend deneyimi. Kubernetes/network tarafında pratik az;
açıklarken varsayım yapma, adımları göster.

---

## Mevcut durum

**Tamamlanan:** F0 (iskelet), F1 (alım hattı), F2 (LLM Gateway). CI'da container'lı çalışma henüz doğrulanmadı.
**Sırada:** F3 — Blazor dashboard + haftalık özet, PII maskeleme

## Faz planı

| # | Faz | Durum |
|---|---|---|
| F0 | İskelet: solution, Aspire, boş servisler, CI | ✅ |
| F1 | Alım hattı: API → Service Bus → Worker → SQL | ✅ |
| F2 | LLM Gateway: YARP + `IChatClient`, rate limit, Redis cache | ✅ |
| F3 | Blazor dashboard + haftalık özet (MVP) | ⬜ |
| F4 | Azure altyapısı (Bicep): VNet, AKS (network policy motoru açık), private endpoint | ⬜ |
| F5 | CD + scale-out: Helm, KEDA, HPA, k6; gateway'de istemci doğrulama (token); faz sonunda network policy kuralları | ⬜ |
| F6 | Ops Copilot: agent + MCP araçları | ⬜ |
| F7 | (opsiyonel) AGC, fallback, canary | ⬜ |

**Kural:** Faz sırası atlanmaz. Gelecek fazların kodunu şimdiden yazma.

---

## Klasör yapısı

```
feedback-insight/
├── global.json                       # SDK sabitleme + Microsoft.Testing.Platform
├── FeedbackInsight.slnx
├── src/
│   ├── FeedbackInsight.AppHost/          # Aspire orkestrasyon (yerel)
│   ├── FeedbackInsight.ServiceDefaults/  # OTel, health check, service discovery
│   ├── FeedbackInsight.Contracts/        # kuyruk mesajları, kuyruk adları
│   ├── FeedbackInsight.Data/             # EF Core DbContext, entity, migration'lar
│   ├── FeedbackInsight.MigrationService/ # şemayı uygulayıp çıkar (AKS'te Job)
│   ├── FeedbackInsight.Ingest.Api/       # geri bildirim alımı
│   ├── FeedbackInsight.Classifier.Worker/# kuyruk tüketicisi
│   ├── FeedbackInsight.Llm.Gateway/      # LLM erişim katmanı (YARP, rate limit, cache)
│   ├── FeedbackInsight.Llm.Stub/         # testler/CI için OpenAI uyumlu sahte model
│   └── FeedbackInsight.Insights.Web/     # Blazor dashboard
├── tests/FeedbackInsight.Tests/          # integration (Aspire.Hosting.Testing) + unit test
├── docs/ (adr, architecture, devlog.md)
└── .github/workflows/ci.yml
```

Aspire kaynak adları tek yerde: `src/FeedbackInsight.AppHost/ResourceNames.cs`. Testler de buradan okur.

---

## Teknoloji kararları

| Teknoloji | Ne için | Faz |
|---|---|---|
| .NET 10, Minimal API | Backend | F0 |
| .NET Aspire 17 | Yerel orkestrasyon, dashboard | F0 |
| xUnit v3 + Aspire.Hosting.Testing | Integration test | F0 |
| GitHub Actions | CI/CD | F0 |
| `Azure.Messaging.ServiceBus` (Basic tier) | Kuyruk | F1 |
| Azure SQL (ücretsiz teklif) + EF Core | Veri | F1 |
| YARP + Microsoft.Extensions.AI | LLM Gateway | F2 |
| Redis (cluster içinde tek instance) | Ortak rate limit + cache | F2 |
| Azure OpenAI (`gpt-5.4-nano`) | Sınıflandırma | F2 |
| Blazor (Interactive Server) | Dashboard | F3 |
| Bicep | IaC | F4 |
| AKS Standard + add-on'lar, Helm | Barındırma, scale-out | F4–F5 |
| ghcr.io | Image registry | F5 |
| Microsoft Agent Framework + MCP C# SDK | Ops Copilot | F6 |

### Bilinçli olarak KULLANILMAYANLAR

| Teknoloji | Neden yok |
|---|---|
| MassTransit | Retry/dead-letter/competing consumer çıplak görülsün; v9 ticari lisans |
| Azure Container Registry | ghcr.io ücretsiz |
| Static Web Apps | Blazor AKS'te ingress arkasında |
| Managed Grafana | Sabit maliyet; Container Insights + App Insights yeterli |
| Spot node pool | Ek karmaşıklık; tasarrufu `az aks stop` sağlıyor |

**Yeni bağımlılık eklemeden önce sor.**

---

## Kimlik ve güvenlik

- Anahtar / connection string yok: `DefaultAzureCredential`, bulutta Workload Identity.
- Sırlar `dotnet user-secrets` ile; `appsettings.json` yalnız sır olmayan konfigürasyon.

## Kod standartları

- Nullable açık; async metotlar `Async` sonekli ve `CancellationToken` alır.
- Kod ve yorum İngilizce, sohbet Türkçe. Yorumlar kısa, tek satır.
- `catch { }` yasak.

## Çalışma şekli

- **Md dosyalarını güncel tutmak Claude Code'un görevidir** (`CLAUDE.md`, `README.md`, `docs/devlog.md`,
  `docs/architecture/resources.md`, `docs/adr/README.md`). Her güncellemeden önce hangi dosyada ne değişeceği
  geliştiriciye kısaca bildirilir.
- Her faz sonunda, büyük değişikliklerde ve alınan kararlarda `docs/devlog.md` güncellenir; gözlemlenmeyen şey yazılmaz.
- **ADR'leri geliştirici yazar.** Claude Code yalnızca başlık önerir.
- Git komutları önce söylenir; commit/push geliştiricidedir.
- Yeni Azure kaynağı önce `docs/architecture/resources.md` envanterine girer.
