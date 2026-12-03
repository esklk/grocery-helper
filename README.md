# grocery-helper

Telegram-бот: пришлите список блюд на неделю и получите список покупок,
отсортированный по порядку обхода магазина. Дизайн: `docs/superpowers/specs/`.

## Настройка

1. Создайте бота у `@BotFather` и получите токен.
2. Задайте общий PIN через `Telegram__EnrollmentPin` и передайте его пользователям безопасным
   способом. Не отправляйте PIN в групповой чат.
3. Новый пользователь подключается в личном чате: отправляет `/start`, затем вводит общий PIN.
   После успешного ввода бот сохраняет его Telegram ID в SQLite. Три неверные попытки приводят
   к постоянной блокировке этого ID; для разблокировки владелец должен удалить запись блокировки
   из таблицы `pin_enrollments` в SQLite.
4. Для работы бота в группе отключите режим приватности у BotFather (`/setprivacy` → Disable),
   иначе бот не увидит обычные сообщения.
5. Недельная копия базы отправляется подключённым пользователям в личные сообщения. Каждый из
   них должен хотя бы один раз открыть личный чат с ботом и отправить `/start`.

## Переменные окружения

| Переменная | Назначение |
|---|---|
| `Telegram__Token` | Токен бота (обязательно) |
| `Telegram__EnrollmentPin` | Общий PIN для самостоятельного подключения в личном чате (обязательно) |
| `Database__Path` | Путь к файлу SQLite (в Docker по умолчанию `/data/grocery.db`) |
| `Llm__Url` | Полный URL chat-completions; пустое значение отключает LLM |
| `Llm__ApiKey` | Ключ API (в Azure передаётся через Container Apps Key Vault secret reference) |
| `Llm__Model` | Имя модели (для Azure OpenAI можно оставить пустым) |
| `Llm__ApiKeyHeader` | `Authorization` (Bearer) или `api-key` (Azure OpenAI) |

LLM необязательна: без неё бот работает, но для новых блюд не будет черновика-подсказки.
Не добавляйте токен или ключ LLM в исходный код или конфигурационные файлы, попадающие в Git.

## Запуск локально

```bash
export Telegram__Token='ваш-токен'
export Telegram__EnrollmentPin='ваш-общий-pin'
dotnet run --project src/GroceryHelper
```

Для одноразового запуска переменные можно задать перед командой:

```bash
Telegram__Token='ваш-токен' Telegram__EnrollmentPin='ваш-общий-pin' \
  dotnet run --project src/GroceryHelper
```

## Docker

```bash
docker build -t grocery-helper .
docker run -d --name grocery-helper --restart unless-stopped \
  -e Telegram__Token='ваш-токен' \
  -e Telegram__EnrollmentPin='ваш-общий-pin' \
  -v grocery-data:/data grocery-helper
```

Данные SQLite хранятся в `/data/grocery.db` на именованном томе `grocery-data`.
Для обновления: соберите новый образ, пересоздайте контейнер с тем же томом и переменными окружения.

## Azure

Приложение использует Telegram long polling и не открывает HTTP-порт, поэтому оно развёртывается
как worker в Azure Container Apps без ingress. ACR хранит Docker-образы; Azure Files монтируется
в `/data` для сохранения SQLite между перезапусками. Используется одна реплика, чтобы не запускать
несколько poller-ов. При деплое workflow сначала деактивирует прежнюю ревизию, затем запускает
новую; polling кратковременно приостанавливается.

Однократное создание ресурсов требует Azure CLI, выбранной подписки и прав на создание ресурсов
и role assignments. Скрипт зарегистрирует необходимые Azure resource providers, создаст resource
group, ACR, Storage account, Container Apps environment, Log Analytics workspace и начальный
образ. Container Apps отправляет container stdout/stderr и системные логи в Log Analytics; их
можно искать в Azure Portal в workspace через **Logs** (таблицы `ContainerAppConsoleLogs_CL` и
`ContainerAppSystemLogs_CL`). Хранение настроено на 30 дней. В Azure это аналогично CloudWatch:
Azure Monitor — сервис мониторинга, а Log Analytics — место хранения и запросов логов. Расходы
на Log Analytics зависят от объёма ingestion, поэтому учитывайте их при provisioning.

Для существующего deployment обновите только logging resources, не пересоздавая настройки приложения:

```bash
az deployment group create \
  --resource-group "$AZURE_RESOURCE_GROUP" \
  --template-file infra/azure/logging.bicep \
  --parameters location="${AZURE_LOCATION:-westeurope}"
```

Для полного reconciliation существующей production-инфраструктуры используйте сохранённые
не-секретные параметры и текущий image tag:

```bash
current_image="$(az containerapp show \
  --name grocery-helper \
  --resource-group "$AZURE_RESOURCE_GROUP" \
  --query properties.template.containers[0].image \
  --output tsv)"
az deployment group create \
  --resource-group "$AZURE_RESOURCE_GROUP" \
  --template-file infra/azure/main.bicep \
  --parameters @infra/azure/production.parameters.json \
    containerImage="$current_image"
```

```bash
export AZURE_RESOURCE_GROUP='grocery-helper-rg'
export AZURE_LOCATION='westeurope'
export AZURE_KEY_VAULT_NAME='your-existing-vault-name'
# Optional; defaults to AZURE_RESOURCE_GROUP.
export AZURE_KEY_VAULT_RESOURCE_GROUP="$AZURE_RESOURCE_GROUP"
# LLM is disabled by default. To enable Gemini or Groq, choose one:
# export LLM_PROVIDER='Gemini'
# export LLM_PROVIDER='Groq'
bash infra/azure/bootstrap.sh
```

В Key Vault должны существовать secrets `TelegramToken` и `EnrollmentPin`. Для включения
LLM также добавьте secret `GeminiToken` или `GroqToken` для выбранного provider. Это **secrets**,
не Key Vault keys. Key Vault должен использовать Azure RBAC permission model. Bicep создаёт
отдельную managed identity для чтения secrets и назначает ей роль `Key Vault Secrets User` на
этот vault; deployment identity должна иметь право создавать role assignments на vault
(например, Owner или User Access Administrator). Значения secrets не передаются в Bicep или
GitHub Actions.

`llmProvider` принимает `Disabled`, `Gemini` или `Groq`; если параметр не передать, LLM отключён.
Gemini использует модель `models/gemini-3.5-flash` и secret `GeminiToken`; Groq — модель
`qwen/qwen3.8-27b` и secret `GroqToken`. Для прямого Bicep deployment передайте provider:

```bash
az deployment group create -g "$AZURE_RESOURCE_GROUP" --template-file infra/azure/main.bicep \
  --parameters \
    containerImage="$IMAGE" \
    keyVaultName="$AZURE_KEY_VAULT_NAME" \
    keyVaultResourceGroup="${AZURE_KEY_VAULT_RESOURCE_GROUP:-$AZURE_RESOURCE_GROUP}" \
    llmProvider=Gemini
```

Bicep configures versionless Key Vault references; Container Apps reads the values using its
managed identity. Image-only deployments via `infra/azure/deploy.sh` leave these settings intact
and do not need access to the vault or secret values.

Для автоматического деплоя добавьте GitHub-to-Azure OIDC identity и repository variables:

```bash
export AZURE_RESOURCE_GROUP='grocery-helper-rg'
bash infra/azure/configure-github-oidc.sh
```

Скрипт создаёт federated credential только для `main`, назначает права на push в ACR и обновление
Container App, затем записывает необходимые несекретные значения через `gh`. Он не создаёт
client secret.

### CI/CD

| Workflow | Запуск | Что делает |
| --- | --- | --- |
| `CI` | каждый push в `main` и каждый pull request | юнит-тесты и проверочная сборка Docker-образа (без публикации) |
| `Release` | вручную: Actions → `Release` → Run workflow (только `main`) | выпускает новую версию и, опционально, деплоит её |
| `Deploy specific version` | вручную: Actions → `Deploy specific version` → Run workflow (только `main`) | деплоит уже выпущенную версию: откат или повторный деплой |
| `Switch production LLM` | вручную: Actions → `Switch production LLM` → Run workflow (только `main`) | переключает production между `Disabled`, `Gemini` и `Groq` без сборки или смены образа |

**Релиз.** В `Release` выберите `bump` (`patch`, `minor` или `major`) и `deploy` (по умолчанию включён).
Workflow берёт последний git-тег `vX.Y.Z` (если тегов нет, начинает с `v0.0.0`), увеличивает нужную
часть версии, прогоняет тесты и собирает образ с `VERSION` (попадает в версию сборки приложения).
Образ публикуется в ACR как `grocery-helper:X.Y.Z` и `grocery-helper:latest`; только после этого
создаются git-тег `vX.Y.Z` и GitHub Release с автоматическими заметками, так что неудачная сборка не
оставляет тега. Если `deploy` включён, следующий job деплоит именно эту версию. Снимите `deploy`,
чтобы только выпустить версию.

**Откат.** В `Deploy specific version` укажите `version` в формате `1.2.3`; workflow проверит, что
образ есть в ACR, и задеплоит его. Деплой всегда использует явный тег версии, а не `latest`.

**Переключение LLM.** В `Switch production LLM` выберите `Disabled`, `Gemini` или `Groq`.
Для Gemini/Groq соответствующий Key Vault secret (`GeminiToken` или `GroqToken`) должен быть
создан заранее. Workflow использует уже настроенную в Container App Key Vault managed identity,
не читает значение секрета и не меняет образ. Переключение использует ту же блокировку, что и
деплои, и ожидает остановки старой ревизии до запуска новой.

Оба деплоя используют `infra/azure/deploy.sh` и общую блокировку `azure-production`, поэтому не
пересекаются. Во время замены скрипт деактивирует предыдущую ревизию, а после запуска проверяет новую.
При ошибке деплоя он пытается снова активировать предыдущую ревизию.

SQLite остаётся на Azure Files с `journal_mode=DELETE` и одной репликой; проверьте работу SQLite
на Azure mount при первом запуске. Отдельная Azure-копия базы пока не настраивается: `/backup`
отправляет копию в Telegram подключённым пользователям и служит текущим способом восстановления.
Для LLM при необходимости добавьте `Llm__Url`, `Llm__ApiKey` и остальные настройки как Container
Apps secrets и переменные окружения, а не в GitHub workflow.

## Перенос на другой хостинг

Создайте резервную копию командой `/backup` или остановите приложение и скопируйте
`/data/grocery.db`. Поместите файл на постоянный том нового хоста и запустите тот же образ
с теми же переменными окружения.
