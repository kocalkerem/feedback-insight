# Feedback Insight

AI destekli müşteri geri bildirim platformu: alım → kuyruk → LLM ile sınıflandırma → dashboard.
Öğrenme projesi; hedefler ve kurallar [CLAUDE.md](CLAUDE.md) içinde.

## Durum

F0 (iskelet), F1 (alım hattı) ve F2 (LLM Gateway, gerçek sınıflandırma) tamamlandı. Sırada F3: dashboard.

## Gerekenler

- .NET SDK 10 (`global.json` 10.0.303, `latestFeature`)
- Docker Desktop, çalışır durumda (Service Bus emulator, SQL Server, Redis container'ları; ilk açılış ~1,9 GB image çeker)
- Azure CLI ile `az login`: gateway Azure OpenAI'ye bu oturumla gider (endpoint ve deployment AppHost
  `appsettings.json` → `Parameters`). Rolün olmasa da çalıştırmak için sahte model:
  `dotnet run --project src/FeedbackInsight.AppHost -- --FeedbackInsight:FakeLlm=true`

## Çalıştırma

```powershell
dotnet run --project src/FeedbackInsight.AppHost
```

Konsolda yazan Aspire dashboard adresini aç; tüm servisler orada görünür.

Örnek istek (`ingest-api` adresi dashboard'da; `Idempotency-Key` isteğe bağlı bir GUID):

```powershell
Invoke-RestMethod -Method Post -Uri http://localhost:<port>/api/feedback -ContentType application/json -Headers @{ 'Idempotency-Key' = [guid]::NewGuid() } -Body '{"text":"Delivery was late, urgent!","source":"email","customerRef":"C-42"}'
```

API 202 ve `feedbackId` döner; kaydı worker sınıflandırıp SQL'e yazar.

## Test

```powershell
dotnet test --solution FeedbackInsight.slnx
```

Testler AppHost'u test içinde ayağa kaldırır (Docker gerekir); servislerin sağlığını ve
uçtan uca akışı (POST → kuyruk → worker → SQL) doğrular.
`global.json` testleri Microsoft.Testing.Platform ile çalıştırır (.NET 10 SDK'da VSTest modu
xUnit v3 ile çalışmıyor).

## Yapı

```
src/FeedbackInsight.AppHost/           Aspire orkestrasyon
src/FeedbackInsight.ServiceDefaults/   OpenTelemetry, health check, service discovery
src/FeedbackInsight.Contracts/         kuyruk mesajları
src/FeedbackInsight.Data/              EF Core, migration'lar
src/FeedbackInsight.MigrationService/  şema kurulumu
src/FeedbackInsight.Ingest.Api/        geri bildirim alımı
src/FeedbackInsight.Classifier.Worker/ kuyruk tüketicisi
src/FeedbackInsight.Llm.Gateway/       LLM erişim katmanı
src/FeedbackInsight.Insights.Web/      Blazor dashboard
tests/FeedbackInsight.Tests/           integration testler
docs/                                  ADR, envanter, devlog
```
