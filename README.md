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
| `Llm__ApiKey` | Ключ API |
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
group, ACR, Storage account, Container Apps environment и начальный образ. Эти ресурсы могут
создавать расходы в Azure.

```bash
export AZURE_RESOURCE_GROUP='grocery-helper-rg'
export AZURE_LOCATION='westeurope'
bash infra/azure/bootstrap.sh
```

До запуска реплики сохраните токен и PIN в Container Apps secrets и подключите их к переменным
окружения. Ввод через `read -s` не отображает значения и не сохраняет их в shell history:

```bash
read -r -s -p 'Telegram bot token: ' TELEGRAM_TOKEN; printf '\n'
read -r -s -p 'Enrollment PIN: ' ENROLLMENT_PIN; printf '\n'
az containerapp secret set -g "$AZURE_RESOURCE_GROUP" -n grocery-helper \
  --secrets "telegram-token=$TELEGRAM_TOKEN" "enrollment-pin=$ENROLLMENT_PIN"
az containerapp update -g "$AZURE_RESOURCE_GROUP" -n grocery-helper \
  --set-env-vars \
    'Telegram__Token=secretref:telegram-token' \
    'Telegram__EnrollmentPin=secretref:enrollment-pin' \
    'Database__Path=/data/grocery.db' \
  --min-replicas 1 --max-replicas 1
unset TELEGRAM_TOKEN ENROLLMENT_PIN
```

Повторный `az deployment group create` с `main.bicep` перезаписывает конфигурацию приложения. Передайте
секреты параметрами `telegramToken` и `enrollmentPin` (и текущий `containerImage`), иначе секреты и
ссылки на них в переменных окружения будут удалены:

```bash
az deployment group create -g "$AZURE_RESOURCE_GROUP" --template-file infra/azure/main.bicep \
  --parameters containerImage="$IMAGE" telegramToken="$TELEGRAM_TOKEN" enrollmentPin="$ENROLLMENT_PIN"
```

Для автоматического деплоя добавьте GitHub-to-Azure OIDC identity и repository variables:

```bash
export AZURE_RESOURCE_GROUP='grocery-helper-rg'
bash infra/azure/configure-github-oidc.sh
```

Скрипт создаёт federated credential только для `main`, назначает права на push в ACR и обновление
Container App, затем записывает необходимые несекретные значения через `gh`. Он не создаёт
client secret. После этого на каждый push и pull request запускается workflow `CI` (юнит-тесты). Релиз запускается вручную: Actions → `Release` → Run workflow, где выбираются `bump` (patch/minor/major) и `deploy`. Workflow вычисляет следующую semver-версию по последнему git-тегу `vX.Y.Z` (первый релиз — `0.0.1` и т. д.), прогоняет тесты, публикует образ в ACR с тегами `X.Y.Z` и `latest`, создаёт тег и GitHub Release и, если `deploy` включён, деплоит эту версию. Откат или повторный деплой готовой версии: Actions → `Deploy specific version` → Run workflow с указанием `version`. Во время замены workflow
деактивирует предыдущую ревизию, а после запуска проверяет новую. При ошибке деплоя он пытается снова
активировать предыдущую ревизию. Деплой можно запустить только для `main`.

SQLite остаётся на Azure Files с `journal_mode=DELETE` и одной репликой; проверьте работу SQLite
на Azure mount при первом запуске. Отдельная Azure-копия базы пока не настраивается: `/backup`
отправляет копию в Telegram подключённым пользователям и служит текущим способом восстановления.
Для LLM при необходимости добавьте `Llm__Url`, `Llm__ApiKey` и остальные настройки как Container
Apps secrets и переменные окружения, а не в GitHub workflow.

## Перенос на другой хостинг

Создайте резервную копию командой `/backup` или остановите приложение и скопируйте
`/data/grocery.db`. Поместите файл на постоянный том нового хоста и запустите тот же образ
с теми же переменными окружения.
