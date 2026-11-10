#!/usr/bin/env bash
set -euo pipefail

readonly repository="esklk/grocery-helper"
resource_group="${AZURE_RESOURCE_GROUP:?Set AZURE_RESOURCE_GROUP first}"
app_name="grocery-helper"

command -v az >/dev/null
command -v gh >/dev/null
gh auth status --hostname github.com >/dev/null

subscription_id="$(az account show --query id --output tsv)"
tenant_id="$(az account show --query tenantId --output tsv)"
acr_name="$(az deployment group show \
  --name grocery-helper-infrastructure \
  --resource-group "$resource_group" \
  --query properties.outputs.acrName.value \
  --output tsv)"
acr_id="$(az acr show --name "$acr_name" --resource-group "$resource_group" --query id --output tsv)"
app_id="$(az containerapp show \
  --name "$app_name" \
  --resource-group "$resource_group" \
  --query id \
  --output tsv)"

client_id="$(az ad app create \
  --display-name grocery-helper-github-deploy \
  --sign-in-audience AzureADMyOrg \
  --query appId \
  --output tsv)"
service_principal_id="$(az ad sp create --id "$client_id" --query id --output tsv)"

federated_credential="$(mktemp)"
trap 'rm -f -- "$federated_credential"' EXIT
# This repository uses immutable OIDC subjects that include the numeric owner and repo IDs.
owner_id="$(gh api "repos/$repository" --jq .owner.id)"
repository_id="$(gh api "repos/$repository" --jq .id)"
subject="repo:${repository%%/*}@${owner_id}/${repository#*/}@${repository_id}:ref:refs/heads/main"
printf '{"name":"github-main","issuer":"https://token.actions.githubusercontent.com","subject":"%s","description":"Deploy Grocery Helper from main","audiences":["api://AzureADTokenExchange"]}\n' \
  "$subject" \
  >"$federated_credential"
az ad app federated-credential create \
  --id "$client_id" \
  --parameters "$federated_credential" \
  --output none

az role assignment create \
  --assignee-object-id "$service_principal_id" \
  --assignee-principal-type ServicePrincipal \
  --role AcrPush \
  --scope "$acr_id" \
  --output none
az role assignment create \
  --assignee-object-id "$service_principal_id" \
  --assignee-principal-type ServicePrincipal \
  --role Contributor \
  --scope "$app_id" \
  --output none

gh variable set AZURE_CLIENT_ID --repo "$repository" --body "$client_id"
gh variable set AZURE_TENANT_ID --repo "$repository" --body "$tenant_id"
gh variable set AZURE_SUBSCRIPTION_ID --repo "$repository" --body "$subscription_id"
gh variable set AZURE_RESOURCE_GROUP --repo "$repository" --body "$resource_group"
gh variable set AZURE_ACR_NAME --repo "$repository" --body "$acr_name"
gh variable set AZURE_CONTAINER_APP_NAME --repo "$repository" --body "$app_name"

echo "GitHub OIDC identity and repository variables are configured for $repository."
