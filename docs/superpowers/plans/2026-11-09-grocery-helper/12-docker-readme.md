> Общий контекст, глобальные ограничения и Review Focus: [00-overview.md](00-overview.md). Выполняйте задачи по порядку.

# Task 12: Docker, README и ручной прогон

**Files:**
- Create: `Dockerfile`, `.dockerignore`, `README.md`

**Interfaces:**
- Consumes: рабочее приложение из Task 11.
- Produces: образ, запускаемый командой из README; документ с настройкой и развёртыванием.

- [ ] **Step 1: Создать `Dockerfile`**

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY GroceryHelper.sln .
COPY src/GroceryHelper/GroceryHelper.csproj src/GroceryHelper/
COPY tests/GroceryHelper.Tests/GroceryHelper.Tests.csproj tests/GroceryHelper.Tests/
RUN dotnet restore
COPY . .
RUN dotnet publish src/GroceryHelper/GroceryHelper.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0
WORKDIR /app
COPY --from=build /app .
ENV DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=true \
    Database__Path=/data/grocery.db
VOLUME /data
ENTRYPOINT ["dotnet", "GroceryHelper.dll"]
```

- [ ] **Step 2: Создать `.dockerignore`**

```
**/bin/
**/obj/
.git/
data/
*.db
docs/
```

- [ ] **Step 3: Создать `README.md`**

````markdown
# grocery-helper

Telegram-бот: присылаете список блюд на неделю, получаете список покупок,
отсортированный по порядку обхода магазина. Дизайн: `docs/superpowers/specs/`.

## Настройка

1. Создайте бота у `@BotFather`, получите токен.
2. Узнайте свой Telegram ID (например, у `@userinfobot`); то же для второго человека.
3. Бот отвечает только пользователям из белого списка. Если используете группу, отключите у бота
   режим приватности в BotFather (`/setprivacy` → Disable), иначе он не увидит обычные сообщения.
   Недельная копия базы приходит в личные сообщения, поэтому каждый разрешённый пользователь
   должен один раз написать боту `/start`.

## Переменные окружения

| Переменная | Назначение |
|---|---|
| `Telegram__Token` | токен бота (обязательно) |
| `Telegram__AllowedUserIds__0`, `__1` | Telegram ID разрешённых пользователей |
| `Database__Path` | путь к файлу SQLite (в образе `/data/grocery.db`) |
| `Llm__Url` | полный URL chat-completions; пусто = без LLM |
| `Llm__ApiKey` | ключ API |
| `Llm__Model` | имя модели (для Azure OpenAI оставить пустым) |
| `Llm__ApiKeyHeader` | `Authorization` (Bearer) или `api-key` (Azure OpenAI) |

Без LLM бот работает полностью: для новых блюд просто нет черновика-подсказки.

## Запуск локально

```bash
dotnet run --project src/GroceryHelper
# с переменными окружения Telegram__Token=... Telegram__AllowedUserIds__0=...
```

## Docker

```bash
docker build -t grocery-helper .
docker run -d --name grocery-helper --restart unless-stopped \
  -e Telegram__Token=... -e Telegram__AllowedUserIds__0=... -e Telegram__AllowedUserIds__1=... \
  -v grocery-data:/data grocery-helper
```

## Azure (справочные команды; проверьте по актуальной документации Azure CLI)

Рекомендуемый вариант: App Service для Linux, тариф B1, контейнер из реестра.
База лежит на постоянном томе `/home`; SQLite работает в режиме `journal_mode=DELETE`,
потому что WAL плохо переносит сетевые диски. Еженедельная копия в Telegram — страховка.

```bash
az group create -n grocery-rg -l westeurope
az acr create -g grocery-rg -n <acrname> --sku Basic
az acr build -r <acrname> -t grocery-helper:latest .
az appservice plan create -g grocery-rg -n grocery-plan --is-linux --sku B1
az webapp create -g grocery-rg -p grocery-plan -n <appname> \
  --container-image-name <acrname>.azurecr.io/grocery-helper:latest
az webapp config appsettings set -g grocery-rg -n <appname> --settings \
  WEBSITES_ENABLE_APP_SERVICE_STORAGE=true Database__Path=/home/grocery.db \
  Telegram__Token=... Telegram__AllowedUserIds__0=...
```

Перед переходом на Azure: убедитесь, что приложение стартует, пишет в `/home/grocery.db`
и переживает перезапуск (`az webapp restart`), а файл базы остаётся на месте.

## Перенос на другой хостинг

Образ самодостаточен. Перенос: `/backup` в боте (или файл `/data/grocery.db`) → положить на
том нового хоста → запустить тот же образ с теми же переменными окружения.
````

- [ ] **Step 4: Проверить сборку образа (если доступен Docker)**

Docker на этой машине не установлен. Если Docker есть на целевой машине: `docker build -t grocery-helper .` — ожидается успешная сборка. Иначе пропустить шаг и убедиться, что `dotnet publish src/GroceryHelper -c Release -o /tmp/gb-publish` проходит и в каталоге есть `GroceryHelper.dll`.

- [ ] **Step 5: Ручной прогон на реальном боте (приёмка)**

Нужны токен бота и Telegram ID. Запустить локально (`dotnet run --project src/GroceryHelper` с переменными из README), затем в Telegram:

1. `/start` — приходит справка.
2. Отправить список из спеки (завтрак/обед/ужин с «х2», «х3» и строкой с «/»). Ожидаемо: сводка «Распознано блюд: …», затем по очереди вопросы про новые блюда.
3. Для каждого нового блюда ввести продукты (с количествами на 1 порцию), выбрать категории кнопками.
4. Итоговый список: продукты сгруппированы в порядке категорий, количества умножены на приёмы × 2 порции, блок «Количество не указано» раскрывается тапом.
5. Отправить тот же список повторно: вопросов нет, список приходит сразу.
6. `/dishes`, `/categories` (поднять категорию, повторить список), `/portions 3`, `/backup` (приходит файл).
7. Перезапустить процесс посреди уточнений: диалог продолжается с того же места.
8. Написать боту с постороннего аккаунта: ответа нет.

Все пункты должны выполняться; найденные расхождения — завести как задачи.

- [ ] **Step 6: Commit**

```bash
git add -A
git commit -m "chore: Dockerfile and README with setup, Docker and Azure notes

Co-Authored-By: Claude Sonnet 5.5 <noreply@anthropic.com>"
git push origin main
```
