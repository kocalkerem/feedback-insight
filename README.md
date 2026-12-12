# Feedback Insight

AI destekli müşteri geri bildirim platformu: alım → kuyruk → LLM ile sınıflandırma → dashboard.
Öğrenme projesi; hedefler ve kurallar [CLAUDE.md](CLAUDE.md) içinde.

## Durum

F0 (iskelet) tamamlandı. Sırada F1: alım hattı.

## Gerekenler

- .NET SDK 10 (`global.json` 10.0.303, `latestFeature`)
- F1'den itibaren Docker Desktop (Service Bus emulator, SQL Server, Redis container'ları)

## Çalıştırma

```powershell
dotnet run --project src/FeedbackInsight.AppHost
```

Konsolda yazan Aspire dashboard adresini aç; tüm servisler orada görünür.

## Test

```powershell
dotnet test --solution FeedbackInsight.slnx
```

Testler AppHost'u test içinde ayağa kaldırır ve servislerin sağlıklı olduğunu doğrular.
`global.json` testleri Microsoft.Testing.Platform ile çalıştırır (.NET 10 SDK'da VSTest modu
xUnit v3 ile çalışmıyor).

## Yapı

```
src/FeedbackInsight.AppHost/           Aspire orkestrasyon
src/FeedbackInsight.ServiceDefaults/   OpenTelemetry, health check, service discovery
src/FeedbackInsight.Ingest.Api/        geri bildirim alımı
src/FeedbackInsight.Classifier.Worker/ kuyruk tüketicisi
src/FeedbackInsight.Llm.Gateway/       LLM erişim katmanı
src/FeedbackInsight.Insights.Web/      Blazor dashboard
tests/FeedbackInsight.Tests/           integration testler
docs/                                  ADR, envanter, devlog
```
