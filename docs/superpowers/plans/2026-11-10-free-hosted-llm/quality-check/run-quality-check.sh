#!/usr/bin/env bash
set -euo pipefail

SCRIPT_DIR="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
SAMPLES_DIR="$SCRIPT_DIR/../samples"
RESULTS_JSONL="$SCRIPT_DIR/quality-check-results.jsonl"
RESULTS_MD="$SCRIPT_DIR/quality-check-results.md"
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

for command in curl jq python3; do
    if ! command -v "$command" >/dev/null 2>&1; then
        printf 'Missing required command: %s\n' "$command" >&2
        exit 1
    fi
done

if [[ -z "${GEMINI_API_KEY:-}" ]]; then
    read -r -s -p "Gemini API key: " GEMINI_API_KEY
    printf '\n'
fi
if [[ -z "${GROQ_API_KEY:-}" ]]; then
    read -r -s -p "Groq API key: " GROQ_API_KEY
    printf '\n'
fi
if [[ -z "$GEMINI_API_KEY" || -z "$GROQ_API_KEY" ]]; then
    printf 'Both provider keys are required.\n' >&2
    exit 1
fi

GEMINI_AUTH="$WORK/gemini-auth-header"
GROQ_AUTH="$WORK/groq-auth-header"
umask 077
printf 'Authorization: Bearer %s\n' "$GEMINI_API_KEY" > "$GEMINI_AUTH"
printf 'Authorization: Bearer %s\n' "$GROQ_API_KEY" > "$GROQ_AUTH"
unset GEMINI_API_KEY GROQ_API_KEY

GEMINI_MODELS="$WORK/gemini-models.json"
GROQ_MODELS="$WORK/groq-models.json"
if ! curl --silent --show-error --fail --max-time 30 \
    -H "@$GEMINI_AUTH" \
    "https://generativelanguage.googleapis.com/v1beta/openai/models" \
    -o "$GEMINI_MODELS"; then
    printf 'Could not retrieve Gemini model list.\n' >&2
    exit 1
fi
if ! curl --silent --show-error --fail --max-time 30 \
    -H "@$GROQ_AUTH" \
    "https://api.groq.com/openai/v1/models" \
    -o "$GROQ_MODELS"; then
    printf 'Could not retrieve Groq model list.\n' >&2
    exit 1
fi

printf '\nAvailable Gemini models:\n'
jq -r '.data[]?.id' "$GEMINI_MODELS"
printf '\nAvailable Groq models:\n'
jq -r '.data[]?.id' "$GROQ_MODELS"

read -r -p "Gemini model ID to test: " GEMINI_MODEL
read -r -p "Groq model ID to test: " GROQ_MODEL
if ! jq -e --arg model "$GEMINI_MODEL" 'any(.data[]?.id; . == $model)' "$GEMINI_MODELS" >/dev/null; then
    printf 'The selected Gemini model is not in the model list.\n' >&2
    exit 1
fi
if ! jq -e --arg model "$GROQ_MODEL" 'any(.data[]?.id; . == $model)' "$GROQ_MODELS" >/dev/null; then
    printf 'The selected Groq model is not in the model list.\n' >&2
    exit 1
fi

python3 -I - "$SAMPLES_DIR" "$WORK" <<'PY'
import re
import sys
from pathlib import Path

samples, work = map(Path, sys.argv[1:])
headers = {"завтрак", "обед", "ужин", "перекус", "перекусы", "полдник"}
numbering = re.compile(r"^\s*(?:\d+\s*[.)]|[-–—•*])\s*")
multiplier = re.compile(r"\s*[хx×]\s*(\d+)\s*$", re.IGNORECASE)
ingredient_quantity = re.compile(
    r"^(?P<name>.+?)\s+(?:[хx×]\s*)?(?P<q>\d+(?:[.,]\d+)?)"
    r"\s*(?P<unit>кг|гр|г|мл|л|шт|уп)?\s*$",
    re.IGNORECASE,
)

def normalized_key(value):
    chars = []
    for char in value.lower():
        if char == "ё":
            char = "е"
        chars.append(char if char.isalnum() else " ")
    return " ".join("".join(chars).split())

def unique(lines):
    result, seen = [], set()
    for line in lines:
        key = normalized_key(line)
        if key and key not in seen:
            seen.add(key)
            result.append(line)
    return result

dishes = []
for filename in ("dishes-plan-a.txt", "dishes-plan-b.txt"):
    for raw in (samples / filename).read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or normalized_key(line) in headers:
            continue
        line = numbering.sub("", line).strip()
        match = multiplier.search(line)
        if match and int(match.group(1)) <= 99:
            if int(match.group(1)) == 0:
                continue
            line = line[:match.start()].strip()
        if line:
            dishes.append(line)

products = []
for filename in ("products-list-a.txt", "products-list-b.txt"):
    for raw in (samples / filename).read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line:
            continue
        match = ingredient_quantity.fullmatch(line)
        products.append(match.group("name").strip() if match else line)

(work / "dishes.txt").write_text("\n".join(unique(dishes)) + "\n", encoding="utf-8")
(work / "products.txt").write_text("\n".join(unique(products)) + "\n", encoding="utf-8")
PY

DISHES=()
PRODUCTS=()
while IFS= read -r line; do
    DISHES+=("$line")
done < "$WORK/dishes.txt"
while IFS= read -r line; do
    PRODUCTS+=("$line")
done < "$WORK/products.txt"
EXPECTED_CALLS=$((2 * (${#DISHES[@]} + ${#PRODUCTS[@]} + 9) + 2))
if (( EXPECTED_CALLS > 300 )); then
    printf 'Refusing to exceed the 300-call limit (estimated %s calls).\n' "$EXPECTED_CALLS" >&2
    exit 1
fi

CATEGORIES=(
    "Фрукты" "Овощи" "Полуфабрикаты" "Молочка" "Печенье и вафли" "Сыры"
    "Копчёности" "Рыба и морепродукты" "Свежее мясо и птица" "Заморозка"
    "Специи, соль, сахар, мука" "Хлеб" "Яйца" "Консервы и закатки"
    "Сухие завтраки и гранола" "Крупы" "Детский раздел" "Напитки и алкоголь"
)
CATEGORIES_TEXT=""
for category in "${CATEGORIES[@]}"; do
    if [[ -n "$CATEGORIES_TEXT" ]]; then
        CATEGORIES_TEXT+="; "
    fi
    CATEGORIES_TEXT+="$category"
done
INGREDIENTS_PROMPT='Ты помощник по составлению списка покупок. Для блюда верни список продуктов, по одному в строке, в формате «Название», «Название N» (N штук на ОДНУ порцию, только для штучных продуктов: яйца, помидоры, куриные ножки) или «Название N г» / «Название N мл» (вес или объём на ОДНУ порцию для сыпучих и жидких продуктов). Без нумерации, без вводных слов. Не больше 12 строк.'
CATEGORY_PROMPT="Выбери для продукта ровно одну категорию магазина из списка и ответь только её названием. Категории: $CATEGORIES_TEXT."

TOTAL_CALLS=2
: > "$RESULTS_JSONL"

request_one() {
    local provider="$1" model="$2" url="$3" auth_file="$4"
    local kind="$5" input="$6" system_prompt="$7"
    local request_file="$WORK/request.json"
    local body_file="$WORK/body.json"
    local headers_file="$WORK/response.headers"
    local meta status seconds curl_status attempt retry_after retry_statuses content error_body

    request_file="$WORK/request-$TOTAL_CALLS.json"
    body_file="$WORK/body-$TOTAL_CALLS.json"
    headers_file="$WORK/headers-$TOTAL_CALLS.txt"
    jq -n --arg model "$model" --arg system "$system_prompt" --arg user "$input" \
        '{model:$model,messages:[{role:"system",content:$system},{role:"user",content:$user}],temperature:0.2}' \
        > "$request_file"

    retry_statuses='[]'
    attempt=0
    while :; do
        if (( TOTAL_CALLS >= 300 )); then
            printf 'Call limit reached before completing the test.\n' >&2
            return 1
        fi
        TOTAL_CALLS=$((TOTAL_CALLS + 1))
        curl_status=0
        meta="$(curl --silent --show-error --connect-timeout 10 --max-time 20 \
            -H "@$auth_file" \
            -H 'Content-Type: application/json' \
            --data-binary "@$request_file" \
            -D "$headers_file" -o "$body_file" \
            -w '%{http_code}\t%{time_total}' "$url")" || curl_status=$?
        IFS=$'\t' read -r status seconds <<< "$meta"
        status="${status:-000}"
        seconds="${seconds:-0}"
        retry_statuses="$(jq -cn --argjson previous "$retry_statuses" --arg status "$status" '$previous + [$status]')"

        if [[ "$status" == "429" && "$attempt" -lt 3 ]]; then
            retry_after="$(awk 'tolower($1) == "retry-after:" {gsub(/\r/, "", $2); print $2; exit}' "$headers_file")"
            if [[ ! "$retry_after" =~ ^[0-9]+$ ]]; then
                retry_after=20
            fi
            sleep "$retry_after"
            attempt=$((attempt + 1))
            continue
        fi
        break
    done

    content=""
    error_body=""
    if [[ "$status" == "200" ]] && content="$(jq -r '.choices[0].message.content // empty' "$body_file" 2>/dev/null)"; then
        :
    else
        error_body="$(head -c 2000 "$body_file" 2>/dev/null || true)"
    fi

    jq -cn \
        --arg provider "$provider" --arg model "$model" --arg kind "$kind" \
        --arg input "$input" --arg system_prompt "$system_prompt" \
        --arg status "$status" --arg seconds "$seconds" --arg content "$content" \
        --arg error_body "$error_body" --argjson curl_status "$curl_status" \
        --argjson status_history "$retry_statuses" \
        '{
            provider:$provider, model:$model, kind:$kind, input:$input,
            system_prompt:$system_prompt, http_status:$status,
            latency_ms:((($seconds|tonumber) * 1000) | round),
            status_history:$status_history, curl_exit_code:$curl_status,
            response:(if $content == "" then null else $content end),
            error_body:(if $error_body == "" then null else $error_body end)
        }' >> "$RESULTS_JSONL"
}

run_candidate() {
    local provider="$1" model="$2" url="$3" auth_file="$4"
    local dish product repetition

    for dish in "${DISHES[@]}"; do
        request_one "$provider" "$model" "$url" "$auth_file" ingredients "$dish" "$INGREDIENTS_PROMPT"
        sleep 2
    done
    for product in "${PRODUCTS[@]}"; do
        request_one "$provider" "$model" "$url" "$auth_file" category "$product" "$CATEGORY_PROMPT"
        sleep 2
    done
    for repetition in 1 2 3; do
        for dish in "${DISHES[@]:0:3}"; do
            request_one "$provider" "$model" "$url" "$auth_file" ingredients "$dish" "$INGREDIENTS_PROMPT"
            sleep 2
        done
    done
}

run_candidate Gemini "$GEMINI_MODEL" \
    "https://generativelanguage.googleapis.com/v1beta/openai/chat/completions" "$GEMINI_AUTH"
run_candidate Groq "$GROQ_MODEL" \
    "https://api.groq.com/openai/v1/chat/completions" "$GROQ_AUTH"

jq -rs '
    def md: tostring | gsub("\\r?\\n"; "<br>") | gsub("\\|"; "\\\\|");
    ([
        "| Provider | Model | Kind | Input | System prompt | Response | HTTP | Latency ms |",
        "| --- | --- | --- | --- | --- | --- | ---: | ---: |"
    ] + [
        .[] | "| \(.provider|md) | \(.model|md) | \(.kind|md) | \(.input|md) | \(.system_prompt|md) | \((.response // .error_body // "")|md) | \(.http_status|md) | \(.latency_ms) |"
    ])[]
' "$RESULTS_JSONL" > "$RESULTS_MD"

rm -f "$GEMINI_AUTH" "$GROQ_AUTH"
printf '\nCompleted. Records: %s\nJSONL: %s\nMarkdown table: %s\n' \
    "$(wc -l < "$RESULTS_JSONL" | tr -d ' ')" "$RESULTS_JSONL" "$RESULTS_MD"
