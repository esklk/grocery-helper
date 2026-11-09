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

Справочные команды для App Service на Linux с тарифом B1 и образом в Azure Container Registry.
Проверьте синтаксис по актуальной документации Azure CLI. Для приватного ACR настройте pull-доступ
веб-приложения к реестру до запуска контейнера.

```bash
az group create -n grocery-rg -l westeurope
az acr create -g grocery-rg -n <acrname> --sku Basic
az acr build -r <acrname> -t grocery-helper:latest .
az appservice plan create -g grocery-rg -n grocery-plan --is-linux --sku B1
az webapp create -g grocery-rg -p grocery-plan -n <appname> \
  --container-image-name <acrname>.azurecr.io/grocery-helper:latest
az webapp config appsettings set -g grocery-rg -n <appname> --settings \
  WEBSITES_ENABLE_APP_SERVICE_STORAGE=true Database__Path=/home/grocery.db \
  Telegram__Token='<ваш-токен>' Telegram__EnrollmentPin='<ваш-общий-pin>'
```

Перед использованием проверьте, что приложение пишет в `/home/grocery.db` и база сохраняется
после перезапуска (`az webapp restart`). SQLite запускается с `journal_mode=DELETE`, поскольку WAL
может быть ненадёжен на сетевых томах. Недельная копия в Telegram — дополнительная страховка,
а не замена проверенной резервной копии.

## Перенос на другой хостинг

Создайте резервную копию командой `/backup` или остановите приложение и скопируйте
`/data/grocery.db`. Поместите файл на постоянный том нового хоста и запустите тот же образ
с теми же переменными окружения.
