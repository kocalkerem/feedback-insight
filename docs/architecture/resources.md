# Kaynak Envanteri

> Buraya girmeyen hiçbir kaynak Azure'da açılmaz.

**Son güncelleme:** F2 sonrası (2026-12-24)
**Bölge:** North Europe (planlanan) · **Resource Group:** `rg-feedbackinsight-dev` (planlanan)

## Azure kaynakları

| Kaynak | Ad (planlanan) | Ne için | Faz | Durum |
|---|---|---|---|---|
| Resource Group | `rg-feedbackinsight-dev` | Yaşam döngüsü sınırı | F4 | ⬜ |
| Service Bus (Basic) | `sb-feedbackinsight-dev` | Geri bildirim kuyruğu | F4 | ⬜ |
| Azure SQL (ücretsiz teklif) | `sql-feedbackinsight-dev` | Sınıflandırılmış kayıtlar | F4 | ⬜ |
| Azure OpenAI | `oai-feedbackinsight-dev` | Sınıflandırma | F2/F4 | ⬜ |
| Key Vault | `kv-feedbackinsight-dev` | Sırlar | F4 | ⬜ |
| Virtual Network | `vnet-feedbackinsight-dev` | AKS + private endpoint | F4 | ⬜ |
| AKS | `aks-feedbackinsight-dev` | Barındırma, scale-out (insighthub ile paylaşılmaz; kullanılmadığında `az aks stop`) | F4 | ⬜ |
| Budget alert | `rg-feedbackinsight-dev` kapsamında | Açık unutulan kaynağı yakalamak | F4 | ⬜ |
| Log Analytics + App Insights | `log-` / `appi-feedbackinsight-dev` | Log, metrik, trace | F4 | ⬜ |

Henüz bu projeye ait Azure kaynağı açılmadı.

**Paylaşılan (F2'den itibaren, yalnız yerel geliştirme):** insighthub'ın `oai-insighthub-dev01` / `gpt-5.4-nano`
deployment'ı, geliştiricinin `az login` kimliğiyle. TPM kotası iki projede ortak; kendi `oai-feedbackinsight-dev`
kaynağı F4'te Bicep ile açılır.

## Geliştirme araçları

| Araç | Faz | Durum |
|---|---|---|
| .NET SDK 10 | F0 | ✅ |
| Aspire proje şablonları 17.0.1 | F0 | ✅ |
| Docker Desktop | F1 | ✅ kurulu |
| Azure CLI, kubectl, Helm, k6 | F4–F5 | ⬜ |

## Yerel container'lar (Aspire yönetir)

| Container | Ne için | Not |
|---|---|---|
| Service Bus emulator (`servicebus-emulator:2.0.1`) | `feedback-received` kuyruğu | Kendi mssql container'ını da açar; kuyruk TTL varsayılanı 1 sa |
| SQL Server (`Aspire.Hosting.SqlServer`) | `feedbackdb` | Yerelde data volume'lü; testlerde volume'süz |
| Redis (`Aspire.Hosting.Redis`) | Gateway rate limit + yanıt cache'i | Volume yok; TLS ve parola ile açılır (`redis-cli --tls`) |

## Yerel disk düzeni

- Proje: `D:\feedback-insight`
- NuGet önbelleği: `D:\nuget\packages` (kullanıcı ortam değişkeni `NUGET_PACKAGES`)
