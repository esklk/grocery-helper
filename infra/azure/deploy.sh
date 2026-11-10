#!/usr/bin/env bash
set -euo pipefail

resource_group="${AZURE_RESOURCE_GROUP:?Missing AZURE_RESOURCE_GROUP}"
app_name="${AZURE_CONTAINER_APP_NAME:?Missing AZURE_CONTAINER_APP_NAME}"
acr_name="${AZURE_ACR_NAME:?Missing AZURE_ACR_NAME}"
image_tag="${IMAGE_TAG:?Missing IMAGE_TAG}"
image="${acr_name}.azurecr.io/grocery-helper:${image_tag}"

mapfile -t previous_revisions < <(az containerapp revision list \
  --name "$app_name" \
  --resource-group "$resource_group" \
  --query "[?properties.active].name" \
  --output tsv)
if (( ${#previous_revisions[@]} == 0 )); then
  echo "No active revision found for $app_name; refusing to deploy." >&2
  exit 1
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
    echo "Deployment failed; restoring the previous active revision." >&2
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

# Deactivation is asynchronous: the old replica keeps running (and polling Telegram / writing the
# SQLite file) until the revision reports inactive. Wait so two instances never overlap.
for revision in "${previous_revisions[@]}"; do
  for attempt in {1..36}; do
    is_active="$(az containerapp revision show \
      --name "$app_name" \
      --resource-group "$resource_group" \
      --revision "$revision" \
      --query properties.active \
      --output tsv 2>/dev/null || true)"
    [[ "$is_active" != "true" ]] && break
    sleep 5
  done
  if [[ "$is_active" == "true" ]]; then
    echo "Revision $revision is still active after deactivation; refusing to start a second instance." >&2
    exit 1
  fi
done

az containerapp update \
  --name "$app_name" \
  --resource-group "$resource_group" \
  --image "$image" \
  --only-show-errors \
  --output none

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
      echo "Deployed $image as $latest_revision."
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
