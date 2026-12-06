# Azure deployment with GitHub Actions

## Goal

Deploy Grocery Helper to Azure and automatically publish each commit pushed to
`main`, without storing cloud credentials or application secrets in the repository.

## Recommended architecture

- **Azure Container Apps** running the existing Docker image as a background worker.
  The app uses Telegram long polling and does not expose an HTTP endpoint, so it
  should run without ingress rather than as a web app.
- **GitHub Container Registry (GHCR)** stores public versioned images, avoiding
  registry storage and transfer charges. Deploy explicit version tags, not
  `latest`.
- **Azure Files** mounted at `/data` persists the SQLite database across container
  revisions and restarts. Set `Database__Path=/data/grocery.db`.
- Run exactly one replica (`minReplicas=1`, `maxReplicas=1`) to avoid competing
  Telegram pollers and concurrent SQLite access. Use multiple-revision mode so
  the deployment workflow can deactivate the old revision before activating the
  new one. This temporarily takes polling to zero; a short interruption is
  acceptable and avoids overlapping pollers.
- **GitHub Actions with Azure workload identity federation (OIDC)** builds and
  pushes the image, then updates the Container App. No Azure client secret is
  stored in GitHub.

This replaces the current README's App Service recipe: the project is a Worker
service with no HTTP listener, which is not a suitable default for a web-app
container deployment.

## Application configuration and data

- Set `Telegram__Token` and `Telegram__EnrollmentPin` as Container App secrets;
  reference them from the container environment. Configure optional LLM settings
  the same way. Keep secret values out of the workflow and Bicep parameters.
- Keep the existing SQLite `journal_mode=DELETE` behavior and verify database
  writes and migrations on the mounted Azure Files share before relying on it.
  Use one replica only. If SQLite locking or reliability is not acceptable on
  the network share, move persistence to a managed database before production
  rather than scaling the file-backed app.
- Do not configure a separate Azure Files backup for now. Treat the existing
  `/backup` Telegram delivery as the accepted recovery copy and document how to
  restore it into a fresh database. Revisit Azure-side backups if recovery needs
  change.

## Implementation steps

1. **Add infrastructure as code.** Create a small Bicep deployment for the
   resource group contents: Storage account and file share, Container Apps
   environment, and Container App. Configure anonymous pulls from the public
   GHCR package and mount the file share at `/data`. Keep application secrets
   out of Bicep source and deployment outputs.
2. **Configure the worker.** Set no external ingress, one replica,
   multiple-revision mode, persistent volume mounting, database path, and the
   required Telegram secrets. Configure startup/log monitoring. The deployment
   workflow should deactivate the old revision before activating the new one, so
   two Telegram pollers never run against the same bot token.
3. **Set up GitHub-to-Azure OIDC.** Create a federated identity credential scoped
   to this repository's `main` branch. Grant it only the permissions needed to
   update the Container App. GitHub Actions publishes images to GHCR using its
   repository token. Add the client, tenant, subscription, resource group, and
   app names as GitHub repository variables; do not add a service-principal
   password.
4. **Add `.github/workflows/deploy-azure.yml`.** Trigger on pushes to `main` and
   support `workflow_dispatch` for recovery. Grant `contents: read` and
   `id-token: write`. Run tests, build and publish the Docker image to GHCR,
   authenticate to Azure with OIDC, deactivate the active revision, update the
   Container App to that exact image, and wait for the new revision to become
   healthy. If deployment fails, reactivate the previous revision. Do not deploy
   pull requests or arbitrary branches.
5. **Update documentation.** Replace the App Service sample in `README.md` with
   the one-time Azure bootstrap/configuration steps, required GitHub variables,
   deployment behavior, secret setup, persistence, backup, and restore procedure.
6. **Roll out and validate.** First deploy manually to a non-production app or
   during a maintenance window. Enroll a user, create and toggle a checklist,
   restart the app, and verify users, checklist state, and the database persist.
   Verify `/backup`, restore the delivered database file into a fresh database,
   check migration behavior and logs, and confirm only one poller is active after
   deployment. Then push a harmless commit to `main` and confirm the workflow
   deploys its SHA image automatically.

## Acceptance criteria

- A push to `main` runs tests and deploys the corresponding commit-SHA image.
- No bot token, enrollment PIN, LLM key, or Azure client secret is committed or
  exposed in workflow logs.
- The app runs continuously with one active Telegram long-polling instance and
  no public ingress.
- SQLite data survives app restarts and image upgrades; checklist callback state
  and PIN enrollments survive restart.
- `/backup` delivers a database file that can be restored; no separate Azure
  storage backup is required for the initial deployment.

## Operational considerations

- Container Apps must keep one replica running during normal operation.
- A deployment deliberately pauses polling by deactivating the old revision
  before starting the new one. This brief interruption is acceptable and avoids
  overlapping pollers; failed deployments reactivate the prior revision.
- SQLite on Azure Files is a single-instance compromise, not a scale-out database.
  Test file locking and migration behavior on the actual Azure mount. For
  stronger database guarantees or future replicas, plan a separate persistence
  migration.
- Review Azure pricing for the selected region and storage configuration before
  provisioning.
