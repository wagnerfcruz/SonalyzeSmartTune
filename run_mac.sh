#!/bin/bash
# Sonalyze SmartTune — inicia o backend (.NET 8) e o app desktop (Tauri/Vite) a partir do diretório deste script.
#
# O diretório é resolvido a partir do próprio script, então o atalho funciona de qualquer lugar. O `dotnet` vem do PATH
# quando existe lá e, se não, de ~/.dotnet/dotnet (onde o SDK está instalado nesta máquina).

set -u

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR" || exit 1

if command -v dotnet >/dev/null 2>&1; then
  DOTNET="dotnet"
elif [ -x "$HOME/.dotnet/dotnet" ]; then
  DOTNET="$HOME/.dotnet/dotnet"
else
  echo "ERRO: dotnet não encontrado no PATH nem em ~/.dotnet/dotnet." >&2
  echo "Instale o SDK .NET 8 ou ajuste este script para o caminho do seu SDK." >&2
  exit 1
fi

echo "======================================================="
echo "  Sonalyze SmartTune — CoreAudio no Mac                 "
echo "======================================================="

echo "Liberando as portas 5050 e 5173…"
for PORT in 5050 5173; do
  PIDS=$(lsof -t -i:"$PORT" 2>/dev/null)
  if [ -n "$PIDS" ]; then
    kill -9 $PIDS 2>/dev/null
  fi
done
sleep 1

echo "Limpando o cache do Vite…"
rm -rf "$SCRIPT_DIR/frontend/node_modules/.vite" 2>/dev/null

echo "Iniciando o motor DSP em C# (PortAudio)…"
cd "$SCRIPT_DIR/backend/Resonalyze.Api" || exit 1
"$DOTNET" build || exit 1
"$DOTNET" run --no-build --urls="http://127.0.0.1:5050" > /tmp/sonalyze_api.log 2>&1 &
CS_PID=$!

echo "Aguardando o motor C# abrir a porta 5050…"
TIMEOUT=0
while ! nc -z 127.0.0.1 5050 2>/dev/null; do
  sleep 1
  TIMEOUT=$((TIMEOUT + 1))
  if [ "$TIMEOUT" -ge 30 ]; then
    echo "ERRO: o motor C# não subiu a tempo." >&2
    echo "Últimas linhas do log:" >&2
    tail -n 10 /tmp/sonalyze_api.log >&2
    kill "$CS_PID" 2>/dev/null
    exit 1
  fi
done
echo "Motor C# online."

echo "Iniciando a interface (Tauri)…"
cd "$SCRIPT_DIR/frontend" || exit 1
npm run tauri dev &
TAURI_PID=$!

echo "======================================================="
echo " APP RODANDO. Ctrl+C nesta janela desliga tudo."
echo "======================================================="

trap 'echo "Desligando…"; kill -9 $CS_PID 2>/dev/null; kill -9 $TAURI_PID 2>/dev/null; exit' INT TERM
wait $CS_PID $TAURI_PID
