#!/usr/bin/env bash
set -euo pipefail

usage() {
  printf 'Uso:\n  %s start <nome> <branch>\n  %s clean <nome>\n' "$0" "$0" >&2
  exit 2
}

case "${1:-}" in
  start) [[ $# -eq 3 ]] || usage ;;
  clean) [[ $# -eq 2 ]] || usage ;;
  *) usage ;;
esac

nome=$2
if [[ ! "$nome" =~ ^[a-zA-Z0-9][a-zA-Z0-9._-]*$ ]]; then
  printf 'Nome inválido. Comece com uma letra ou número e use apenas letras, números, ponto, hífen ou sublinhado.\n' >&2
  exit 2
fi

cd "$(dirname -- "${BASH_SOURCE[0]}")/.."
repo_root=$(pwd -P)
worktree="../wt-$nome"

case "$1" in
  start)
    branch=$3
    git worktree add -b "$branch" "$worktree" refs/heads/main
    if [[ -d .claude ]]; then
      cp -R .claude "$worktree/"
    fi
    if ! cp -cR frontend/node_modules "$worktree/frontend/node_modules"; then
      printf 'Clone de node_modules indisponível. Instalando pelo lockfile.\n' >&2
      npm --prefix "$worktree/frontend" ci
    fi
    worktree_path="$(dirname -- "$repo_root")/wt-$nome"
    printf 'cd %q && caffeinate -ims claude\n' "$worktree_path"
    ;;
  clean)
    git worktree remove "$worktree"
    ;;
esac
