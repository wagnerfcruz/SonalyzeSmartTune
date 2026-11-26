#!/usr/bin/env bash
set -euo pipefail

if [[ $# -ne 3 ]]; then
  printf 'Uso: %s <caminho-do-worktree> <modelo> <arquivo-de-prompt>\n' "$0" >&2
  exit 2
fi

worktree=$1
model=$2
prompt_file=$3
if [[ ! -f "$prompt_file" || ! -r "$prompt_file" ]]; then
  printf 'Arquivo de prompt indisponível: %s\n' "$prompt_file" >&2
  exit 2
fi
case "$prompt_file" in
  /*) ;;
  *) prompt_file="$PWD/$prompt_file" ;;
esac

cd -- "$worktree"
repo_root=$(git rev-parse --show-toplevel)
if [[ ! . -ef "$repo_root" ]]; then
  printf 'Informe a raiz do worktree: %s\n' "$repo_root" >&2
  exit 2
fi

mkdir -p logs
log_file=$(mktemp "logs/claude-$(date +%Y%m%d-%H%M%S)-XXXXXX")
printf 'Log: %s/%s\n' "$(pwd -P)" "$log_file"

run_task() {
  local claude_status=0
  local validation_status=0

  caffeinate -ims claude -p --model "$model" < "$prompt_file" || claude_status=$?

  printf '\nValidação do backend e do frontend\n'
  {
    ~/.dotnet/dotnet test backend/Resonalyze.Tests &&
      npm --prefix frontend test -- --run &&
      npm --prefix frontend run typecheck &&
      npm --prefix frontend run build
  } || validation_status=$?

  printf '\nCódigo de saída do Claude: %s. Código de saída da validação: %s.\n' "$claude_status" "$validation_status"
  if (( claude_status != 0 )); then
    return "$claude_status"
  fi
  return "$validation_status"
}

run_task 2>&1 | tee "$log_file"
