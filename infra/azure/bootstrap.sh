#!/usr/bin/env bash
set -euo pipefail

resource_group="${AZURE_RESOURCE_GROUP:?Set AZURE_RESOURCE_GROUP first}"
location="${AZURE_LOCATION:-westeurope}"
template="infra/azure/main.bicep"

az extension add --name containerapp --upgrade
for provider in Microsoft.App Microsoft.ContainerRegistry Microsoft.Storage Microsoft.ManagedIdentity Microsoft.Authorization Microsoft.OperationalInsights; do
  az provider register --namespace "$provider" --wait
done

az group create --name "$resource_group" --location "$location" --output none
az deployment group create \
  --name grocery-helper-infrastructure \
  --resource-group "$resource_group" \
  --template-file "$template" \
  --parameters location="$location" \
  --output none

acr_name="$(az deployment group show \
  --name grocery-helper-infrastructure \
  --resource-group "$resource_group" \
  --query properties.outputs.acrName.value \
  --output tsv)"

az acr config authentication-as-arm update --registry "$acr_name" --status enabled --output none
az acr build --registry "$acr_name" --image grocery-helper:bootstrap .

acr_login_server="$(az acr show --name "$acr_name" --query loginServer --output tsv)"
az deployment group create \
  --name grocery-helper-application \
  --resource-group "$resource_group" \
  --template-file "$template" \
  --parameters \
    location="$location" \
    containerImage="$acr_login_server/grocery-helper:bootstrap" \
  --output none

app_name="$(az deployment group show \
  --name grocery-helper-application \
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
echo "The bootstrap revision is stopped. Set Telegram secrets and environment references to start the bot."
