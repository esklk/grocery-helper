#!/usr/bin/env bash
set -euo pipefail

resource_group="${AZURE_RESOURCE_GROUP:?Set AZURE_RESOURCE_GROUP first}"
key_vault_name="${AZURE_KEY_VAULT_NAME:?Set AZURE_KEY_VAULT_NAME first}"
key_vault_resource_group="${AZURE_KEY_VAULT_RESOURCE_GROUP:-$resource_group}"
location="${AZURE_LOCATION:-westeurope}"
llm_provider="${LLM_PROVIDER:-Disabled}"
image_repository="${IMAGE_REPOSITORY:-ghcr.io/esklk/grocery-helper}"
image_tag="${IMAGE_TAG:?Set IMAGE_TAG to an existing public GHCR image tag}"
image="${image_repository}:${image_tag}"
template="infra/azure/main.bicep"

docker_config="$(mktemp -d)"
trap 'rm -rf -- "$docker_config"' EXIT
if ! DOCKER_CONFIG="$docker_config" docker pull "$image" >/dev/null; then
  echo "Cannot pull $image anonymously. Make the GHCR package public first." >&2
  exit 1
fi

az extension add --name containerapp --upgrade
for provider in Microsoft.App Microsoft.Storage Microsoft.ManagedIdentity Microsoft.Authorization Microsoft.OperationalInsights Microsoft.Insights; do
  az provider register --namespace "$provider" --wait
done

az group create --name "$resource_group" --location "$location" --output none
key_vault_rbac_enabled="$(az keyvault show \
  --name "$key_vault_name" \
  --resource-group "$key_vault_resource_group" \
  --query properties.enableRbacAuthorization \
  --output tsv)"
if [[ "$key_vault_rbac_enabled" != "true" ]]; then
  echo "Key Vault $key_vault_name must use Azure RBAC authorization." >&2
  exit 1
fi

az deployment group create \
  --name grocery-helper-infrastructure \
  --resource-group "$resource_group" \
  --template-file "$template" \
  --parameters \
    location="$location" \
    keyVaultName="$key_vault_name" \
    keyVaultResourceGroup="$key_vault_resource_group" \
    llmProvider="$llm_provider" \
    containerImage="$image" \
  --output none

app_name="$(az deployment group show \
  --name grocery-helper-infrastructure \
  --resource-group "$resource_group" \
  --query properties.outputs.containerAppName.value \
  --output tsv)"
bootstrap_revision="$(az containerapp show \
  --name "$app_name" \
  --resource-group "$resource_group" \
  --query properties.latestRevisionName \
  --output tsv)"
az containerapp revision deactivate \
  --name "$app_name" \
  --resource-group "$resource_group" \
  --revision "$bootstrap_revision" \
  --only-show-errors \
  --output none

echo "Infrastructure and the initial Container App are ready in $resource_group."
echo "The bootstrap revision is stopped. Key Vault references are configured for Telegram and enrollment."
echo "Image: $image"
echo "LLM provider: $llm_provider."
