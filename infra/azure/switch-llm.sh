#!/usr/bin/env bash
set -euo pipefail

resource_group="${AZURE_RESOURCE_GROUP:?Missing AZURE_RESOURCE_GROUP}"
app_name="${AZURE_CONTAINER_APP_NAME:?Missing AZURE_CONTAINER_APP_NAME}"
provider="${LLM_PROVIDER:?Missing LLM_PROVIDER}"

case "$provider" in
  Disabled)
    ;;
  Gemini)
    api_key_secret_name='GeminiToken'
    app_secret_name='llm-gemini-api-key'
    llm_url='https://generativelanguage.googleapis.com/v1beta/openai/chat/completions'
    llm_model='models/gemini-3.5-flash'
    ;;
  Groq)
    api_key_secret_name='GroqToken'
    app_secret_name='llm-groq-api-key'
    llm_url='https://api.groq.com/openai/v1/chat/completions'
    llm_model='qwen/qwen3.8-27b'
    ;;
  *)
    echo "Unsupported LLM_PROVIDER: $provider" >&2
    exit 1
    ;;
esac

is_unset() {
  [[ -z "$1" || "$1" == 'None' ]]
}

mapfile -t previous_revisions < <(az containerapp revision list \
  --name "$app_name" \
  --resource-group "$resource_group" \
  --query "[?properties.active].name" \
  --output tsv)
if (( ${#previous_revisions[@]} == 0 )); then
  echo "No active revision found for $app_name; refusing to switch providers." >&2
  exit 1
fi

revision_matches_provider() {
  local revision="$1"
  local revision_url revision_model revision_api_key_header revision_api_key_secret

  revision_url="$(az containerapp revision show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --revision "$revision" \
    --query "properties.template.containers[0].env[?name=='Llm__Url'].value | [0]" \
    --output tsv)" || {
    echo "Could not read the configuration for active revision $revision." >&2
    exit 1
  }
  revision_model="$(az containerapp revision show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --revision "$revision" \
    --query "properties.template.containers[0].env[?name=='Llm__Model'].value | [0]" \
    --output tsv)" || {
    echo "Could not read the configuration for active revision $revision." >&2
    exit 1
  }
  revision_api_key_header="$(az containerapp revision show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --revision "$revision" \
    --query "properties.template.containers[0].env[?name=='Llm__ApiKeyHeader'].value | [0]" \
    --output tsv)" || {
    echo "Could not read the configuration for active revision $revision." >&2
    exit 1
  }
  revision_api_key_secret="$(az containerapp revision show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --revision "$revision" \
    --query "properties.template.containers[0].env[?name=='Llm__ApiKey'].secretRef | [0]" \
    --output tsv)" || {
    echo "Could not read the configuration for active revision $revision." >&2
    exit 1
  }

  if [[ "$provider" == 'Disabled' ]]; then
    is_unset "$revision_url" && is_unset "$revision_model" &&
      is_unset "$revision_api_key_header" && is_unset "$revision_api_key_secret"
  else
    [[ "$revision_url" == "$llm_url" && "$revision_model" == "$llm_model" &&
      "$revision_api_key_header" == 'Authorization' && "$revision_api_key_secret" == "$app_secret_name" ]]
  fi
}

active_revisions_match_provider() {
  local revision
  for revision in "${previous_revisions[@]}"; do
    revision_matches_provider "$revision" || return 1
  done
  return 0
}

if active_revisions_match_provider; then
  if [[ "$provider" == 'Disabled' ]]; then
    echo "Production LLM is already disabled."
    exit 0
  else
    echo "Production LLM is already set to $provider."
    exit 0
  fi
fi

if [[ "$provider" != 'Disabled' ]]; then
  key_vault_url="$(az containerapp show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --query "properties.configuration.secrets[?name=='enrollment-pin'].keyVaultUrl | [0]" \
    --output tsv)"
  key_vault_identity="$(az containerapp show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --query "properties.configuration.secrets[?name=='enrollment-pin'].identity | [0]" \
    --output tsv)"

  if [[ -z "$key_vault_url" || "$key_vault_url" == 'None' || -z "$key_vault_identity" || "$key_vault_identity" == 'None' ]]; then
    echo "Could not find the Key Vault URL and managed identity in the app's enrollment-pin secret reference." >&2
    exit 1
  fi

  key_vault_uri="${key_vault_url%%/secrets/*}"
  if [[ "$key_vault_uri" == "$key_vault_url" ]]; then
    echo "Unexpected Key Vault URL in the enrollment-pin secret reference." >&2
    exit 1
  fi

  # Keep provider-specific aliases so existing revisions retain their original Key Vault reference
  # and can be reactivated if the new revision fails.
  az containerapp secret set \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --secrets "${app_secret_name}=keyvaultref:${key_vault_uri}/secrets/${api_key_secret_name},identityref:${key_vault_identity}" \
    --only-show-errors \
    --output none
fi

is_previous_revision() {
  local revision="$1"
  local previous
  for previous in "${previous_revisions[@]}"; do
    [[ "$revision" == "$previous" ]] && return 0
  done
  return 1
}

restore_previous_revision() {
  local exit_code=$?
  local active_revision
  trap - EXIT

  if (( exit_code != 0 )); then
    echo "LLM switch failed; restoring the previous active revision." >&2
    while IFS= read -r active_revision; do
      [[ -z "$active_revision" ]] && continue
      if ! is_previous_revision "$active_revision"; then
        az containerapp revision deactivate \
          --name "$app_name" \
          --resource-group "$resource_group" \
          --revision "$active_revision" \
          --only-show-errors \
          --output none || true
      fi
    done < <(az containerapp revision list \
      --name "$app_name" \
      --resource-group "$resource_group" \
      --query "[?properties.active].name" \
      --output tsv 2>/dev/null || true)

    for active_revision in "${previous_revisions[@]}"; do
      az containerapp revision activate \
        --name "$app_name" \
        --resource-group "$resource_group" \
        --revision "$active_revision" \
        --only-show-errors \
        --output none || true
    done
  fi

  exit "$exit_code"
}
trap restore_previous_revision EXIT

for revision in "${previous_revisions[@]}"; do
  az containerapp revision deactivate \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --revision "$revision" \
    --only-show-errors \
    --output none
done

# Wait for old replicas to stop polling Telegram and writing SQLite before starting another.
for revision in "${previous_revisions[@]}"; do
  for attempt in {1..36}; do
    is_active="$(az containerapp revision show \
      --name "$app_name" \
      --resource-group "$resource_group" \
      --revision "$revision" \
      --query properties.active \
      --output tsv 2>/dev/null || true)"
    [[ "$is_active" != 'true' ]] && break
    sleep 5
  done
  if [[ "$is_active" == 'true' ]]; then
    echo "Revision $revision is still active after deactivation; refusing to start a second instance." >&2
    exit 1
  fi
done

if [[ "$provider" == 'Disabled' ]]; then
  az containerapp update \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --remove-env-vars Llm__Url Llm__Model Llm__ApiKeyHeader Llm__ApiKey \
    --only-show-errors \
    --output none
else
  az containerapp update \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --set-env-vars \
      "Llm__Url=$llm_url" \
      "Llm__Model=$llm_model" \
      'Llm__ApiKeyHeader=Authorization' \
      "Llm__ApiKey=secretref:$app_secret_name" \
    --only-show-errors \
    --output none
fi

latest_revision=''
for attempt in {1..60}; do
  latest_revision="$(az containerapp show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --query properties.latestRevisionName \
    --output tsv 2>/dev/null || true)"
  if [[ -z "$latest_revision" ]]; then
    sleep 5
    continue
  fi

  running_state="$(az containerapp revision show \
    --name "$app_name" \
    --resource-group "$resource_group" \
    --revision "$latest_revision" \
    --query properties.runningState \
    --output tsv 2>/dev/null || true)"
  case "$running_state" in
    Running*)
      trap - EXIT
      echo "Switched production LLM provider to $provider as revision $latest_revision."
      exit 0
      ;;
    Failed|Degraded|"Activation failed"|ActivationFailed)
      echo "Revision $latest_revision entered state: $running_state" >&2
      exit 1
      ;;
  esac
  sleep 5
done

echo "Revision $latest_revision did not reach a running state in time." >&2
exit 1
