# grocery-helper

A Telegram bot that turns a weekly list of dishes into a shopping list sorted
in the order you would walk through a store. Design: `docs/superpowers/specs/`.

## Setup

1. Create a bot with `@BotFather` and obtain its token.
2. Set a shared PIN with `Telegram__EnrollmentPin` and share it with users
   securely. Do not send the PIN in a group chat.
3. A new user enrolls in a private chat by sending `/start` and then entering
   the shared PIN. After successful enrollment, the bot stores the user's
   Telegram ID in SQLite. Three failed attempts permanently block that ID.
   To unblock it, an owner must delete the block record from the
   `pin_enrollments` table in SQLite.
4. To use the bot in a group, disable privacy mode with BotFather
   (`/setprivacy` → Disable); otherwise, the bot will not see regular messages.
5. A weekly database backup is sent to enrolled users in private messages.
   Each user must open a private chat with the bot and send `/start` at least
   once.

## Environment variables

| Variable | Purpose |
|---|---|
| `Telegram__Token` | Bot token (required) |
| `Telegram__EnrollmentPin` | Shared PIN for self-service enrollment in a private chat (required) |
| `Database__Path` | Path to the SQLite file (defaults to `/data/grocery.db` in Docker) |
| `Llm__Url` | Full chat-completions URL; an empty value disables the LLM |
| `Llm__ApiKey` | API key (in Azure, supplied through a Container Apps Key Vault secret reference) |
| `Llm__Model` | Model name (can be left empty for Azure OpenAI) |
| `Llm__ApiKeyHeader` | `Authorization` (Bearer) or `api-key` (Azure OpenAI) |

The LLM is optional: the bot works without it, but will not suggest draft
ingredients for new dishes. Do not put the bot token or LLM API key in source
code or configuration files committed to Git.

## Run locally

```bash
export Telegram__Token='your-token'
export Telegram__EnrollmentPin='your-shared-pin'
dotnet run --project src/GroceryHelper.Telegram/GroceryHelper.Telegram.csproj
```

For a one-off run, set the variables before the command:

```bash
Telegram__Token='your-token' Telegram__EnrollmentPin='your-shared-pin' \
  dotnet run --project src/GroceryHelper.Telegram/GroceryHelper.Telegram.csproj
```

## Docker

```bash
docker build -t grocery-helper .
docker run -d --name grocery-helper --restart unless-stopped \
  -e Telegram__Token='your-token' \
  -e Telegram__EnrollmentPin='your-shared-pin' \
  -v grocery-data:/data grocery-helper
```

SQLite data is stored at `/data/grocery.db` on the named volume `grocery-data`.
To upgrade, build a new image and recreate the container with the same volume
and environment variables.

## Azure

The application uses Telegram long polling and does not open an HTTP port, so
it runs as a worker in Azure Container Apps without ingress. Public GHCR
packages store Docker images without registry storage or transfer charges;
Azure Files is mounted at `/data` to preserve SQLite data across restarts. A
single replica is used to avoid running multiple pollers. During deployment,
the workflow first deactivates the previous revision and then starts the new
one; polling is briefly paused.

Initial resource creation requires Azure CLI, Docker, a selected subscription,
a public GHCR image tag, and permissions to create resources and role
assignments. The script verifies the image can be pulled anonymously, registers
the required Azure resource providers,
creates a resource group, storage account, Container Apps environment, Log
Analytics workspace, and Container App. Container Apps sends container
stdout/stderr and system logs to Log
Analytics. Find them in the Azure portal under **Logs** in the workspace
(tables `ContainerAppConsoleLogs_CL` and `ContainerAppSystemLogs_CL`). Log
retention is set to 30 days. Azure Monitor is the monitoring service, and Log
Analytics stores and queries logs; together they serve a role similar to
CloudWatch. Log Analytics costs depend on ingestion volume, so account for
them when provisioning.

To update only the logging resources for an existing deployment without
recreating application settings:

```bash
az deployment group create \
  --resource-group "$AZURE_RESOURCE_GROUP" \
  --template-file infra/azure/logging.bicep \
  --parameters location="${AZURE_LOCATION:-westeurope}"
```

To fully reconcile existing production infrastructure, use the saved
non-secret parameters and current image tag:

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
# Use a version already published as a public package in GHCR.
export IMAGE_TAG='1.2.3'
# The LLM is disabled by default. To enable Gemini or Groq, choose one:
# export LLM_PROVIDER='Gemini'
# export LLM_PROVIDER='Groq'
bash infra/azure/bootstrap.sh
```

The Key Vault must contain secrets named `TelegramToken` and `EnrollmentPin`.
To enable the LLM, also add the secret `GeminiToken` or `GroqToken` for the
selected provider. These must be **secrets**, not Key Vault keys. The Key Vault
must use the Azure RBAC permission model. Bicep creates a dedicated managed
identity to read secrets and assigns it the `Key Vault Secrets User` role on
the vault. The deployment identity must be allowed to create role assignments
on the vault (for example, it must be an Owner or User Access Administrator).
Secret values are never passed to Bicep or GitHub Actions.

`llmProvider` accepts `Disabled`, `Gemini`, or `Groq`; if omitted, the LLM is
disabled. Gemini uses model `models/gemini-3.5-flash` and secret `GeminiToken`;
Groq uses model `qwen/qwen3.8-27b` and secret `GroqToken`. To deploy Bicep
directly, pass the provider:

```bash
az deployment group create -g "$AZURE_RESOURCE_GROUP" --template-file infra/azure/main.bicep \
  --parameters \
    containerImage="$IMAGE" \
    keyVaultName="$AZURE_KEY_VAULT_NAME" \
    keyVaultResourceGroup="${AZURE_KEY_VAULT_RESOURCE_GROUP:-$AZURE_RESOURCE_GROUP}" \
    llmProvider=Gemini
```

Bicep configures versionless Key Vault references; Container Apps reads the
values using its managed identity. Image-only deployments through
`infra/azure/deploy.sh` leave these settings intact and do not need access to
the vault or secret values.

To enable automatic deployment, add a GitHub-to-Azure OIDC identity and
repository variables:

```bash
export AZURE_RESOURCE_GROUP='grocery-helper-rg'
bash infra/azure/configure-github-oidc.sh
```

The script creates a federated credential for `main` only, grants permission
to update the Container App, then writes the required non-secret values with
`gh`. GitHub Actions uses its repository-scoped token to publish to GHCR; the
Container App pulls the public image anonymously. It does not create a client
secret.

**Make the GHCR package public.** The first image published by GitHub Actions
is private by default. After that first publish, open the repository's
`grocery-helper` package in GitHub, choose **Package settings**, and change
visibility to **Public**. Azure Container Apps cannot pull it anonymously
until this is done. The image is public and anyone can download it; do not put
secrets in the image. On an existing deployment, the release workflow's first
GHCR deployment check will fail safely before changing Azure; after making the
package public, run **Deploy specific version** to finish the migration.

**Migrating an existing ACR deployment.** Publish an image to GHCR, make its
package public as above, and run **Deploy specific version** for that version.
The workflow checks that the image can be pulled anonymously before changing
the app. Confirm that the new Container App revision is running, then remove
the old ACR to stop its charges:

```bash
az acr list --resource-group "$AZURE_RESOURCE_GROUP" --query '[].name' --output tsv
az acr delete --name '<old-acr-name>' --resource-group "$AZURE_RESOURCE_GROUP"
```

The Bicep template no longer creates ACR, but Azure incremental deployments do
not delete resources omitted from the template. Keep the old registry until the
GHCR revision is confirmed running; deleting ACR earlier can prevent rollback
to revisions that still reference its images.

### CI/CD

| Workflow | Trigger | What it does |
|---|---|---|
| `CI` | Every push to `main` and every pull request | Checks PR title format, runs unit tests and builds a Docker image without publishing it |
| `Create release tag` | Every push to `main` | Tests the code, infers the next version from commits since the latest release tag, creates a `vX.Y.Z` tag, and starts `Publish release` |
| `Publish release` | Dispatched by `Create release tag` for the new tag | Builds and publishes the versioned image, creates a GitHub Release, and deploys that version to Azure |
| `Deploy specific version` | Manual: Actions → `Deploy specific version` → Run workflow (only on `main`) | Deploys an already released version for rollback or redeployment |

**Automatic versioning.** The version is based on commits since the latest
reachable `vX.Y.Z` tag. Use these prefixes in the PR title (which becomes the
squash commit subject):

| Prefix | Version increment | Example |
|---|---|---|
| `feat` | Minor | `feat: add shopping list export` |
| `fix` | Patch | `fix(parser): handle empty input` |
| `refactor`, `perf`, `docs`, `test`, `build`, `ci`, `chore`, `style`, `revert` | Patch | `docs: explain release versioning` |
| Any type with `!` before the colon | Major | `feat(api)!: change response format` |
| Any type with a `BREAKING CHANGE:` or `BREAKING-CHANGE:` footer | Major | `refactor: replace storage API` |

Scopes are optional, for example `feat(api): ...`. When several commits are
included in one push, the highest applicable increment wins. Any other
accepted Conventional Commit type—and commits without a recognized prefix—
increments patch.

The `CI` workflow checks pull request titles against the Conventional Commits
format. For squash merges, set the repository's default squash commit message
to the pull request title and require the `CI / pr-title` status check in the
`main` branch ruleset. Then the validated PR title becomes the commit subject
used to select the version bump.

`Create release tag` runs tests before creating the tag. Since GitHub does not
start a new workflow for a tag pushed with the standard `GITHUB_TOKEN`, it
explicitly dispatches `Publish release` on `main` with the version. The
workflow checks out and validates the tagged commit while keeping the `main`
OIDC identity used for Azure authentication. Its run is named with the
version, builds the image with `VERSION` embedded in the application, publishes
`ghcr.io/esklk/grocery-helper:X.Y.Z` and
`ghcr.io/esklk/grocery-helper:latest`, creates a GitHub
Release with generated notes, then deploys that exact version.

**Rollback.** In `Deploy specific version`, enter a `version` in `1.2.3`
format. The workflow checks that the public GHCR image can be pulled and
deploys it. Deployments always use an explicit version tag, never `latest`.

Both deployment workflows use `infra/azure/deploy.sh` and the shared
`azure-production` concurrency lock, so they cannot overlap. During a
replacement, the script deactivates the previous revision and checks the new
one after startup. If deployment fails, it attempts to reactivate the
previous revision.

SQLite remains on Azure Files with `journal_mode=DELETE` and a single
replica; verify SQLite works on the Azure mount during the first run. A
separate Azure database backup is not configured yet: `/backup` sends a copy
to enrolled users on Telegram and remains the current recovery method. If
needed, add `Llm__Url`, `Llm__ApiKey`, and other LLM settings as Container Apps
secrets and environment variables, not in the GitHub workflow.

## Move to another host

Create a backup with `/backup`, or stop the application and copy
`/data/grocery.db`. Put the file on persistent storage on the new host and run
the same image with the same environment variables.
