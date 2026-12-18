#!/bin/bash
# Sonalyze SmartTune — inicia o backend (.NET 8) e o app desktop (Tauri/Vite) a partir do diretório deste script.
#
# O diretório é resolvido a partir do próprio script, então o atalho funciona de qualquer lugar. O `dotnet` vem do PATH
# quando ele tem o SDK .NET 8; senão, de ~/.dotnet/dotnet (onde o SDK está instalado nesta máquina).

set -u

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
cd "$SCRIPT_DIR" || exit 1

LOG_FILE="/tmp/sonalyze_api.log"

# Um `dotnet` no PATH pode existir sem o SDK .NET 8 (só runtime, ou outra versão): o build falhava e o script saía sem
# nem abrir o log. A escolha confere o SDK e cai para ~/.dotnet/dotnet quando o do PATH não serve.
has_dotnet8_sdk() {
  "$1" --list-sdks 2>/dev/null | grep -Eq '^8\.'
}

DOTNET=""
if command -v dotnet >/dev/null 2>&1; then
  PATH_DOTNET="$(command -v dotnet)"
  if has_dotnet8_sdk "$PATH_DOTNET"; then
    DOTNET="$PATH_DOTNET"
  else
    echo "Aviso: o dotnet do PATH ($PATH_DOTNET) não tem o SDK .NET 8; tentando ~/.dotnet/dotnet." >&2
  fi
fi
if [ -z "$DOTNET" ] && [ -x "$HOME/.dotnet/dotnet" ] && has_dotnet8_sdk "$HOME/.dotnet/dotnet"; then
  DOTNET="$HOME/.dotnet/dotnet"
fi
if [ -z "$DOTNET" ]; then
  echo "ERRO: nenhum dotnet com o SDK .NET 8 foi encontrado (nem no PATH nem em ~/.dotnet/dotnet)." >&2
  echo "Instale o SDK .NET 8 ou ajuste este script para o caminho do seu SDK." >&2
  exit 1
fi

echo "dotnet escolhido: $DOTNET (versão $("$DOTNET" --version 2>/dev/null || echo 'desconhecida'))"

echo "======================================================="
echo "  Sonalyze SmartTune — CoreAudio no Mac                 "
echo "======================================================="

echo "Liberando as portas 5050 e 5173…"
for PORT in 5050 5173; do
  # Só quem ESCUTA na porta: sem `-sTCP:LISTEN` o lsof também devolve clientes conectados a ela, e o kill -9 derrubava
  # processos que apenas falavam com o servidor.
  PIDS=$(lsof -t -nP -iTCP:"$PORT" -sTCP:LISTEN 2>/dev/null)
  if [ -n "$PIDS" ]; then
    kill -9 $PIDS 2>/dev/null
  fi
done
sleep 1

echo "Limpando o cache do Vite…"
rm -rf "$SCRIPT_DIR/frontend/node_modules/.vite" 2>/dev/null

echo "Iniciando o motor DSP em C# (PortAudio)…"
cd "$SCRIPT_DIR/backend/Resonalyze.Api" || exit 1

# O build vai para o mesmo log do servidor E para o terminal: antes, uma falha de build saía do script sem deixar rastro
# nenhum em /tmp, e o erro só aparecia como "não conecta na 5050" na interface.
#
# O status é lido de PIPESTATUS, não do `if ! cmd | tee`: numa pipeline o shell devolve o status do ÚLTIMO comando, então
# `tee` mascararia a falha do build e o script seguiria para um `dotnet run` que não tem o que executar.
: > "$LOG_FILE"
"$DOTNET" build 2>&1 | tee -a "$LOG_FILE"
BUILD_STATUS=${PIPESTATUS[0]}
if [ "$BUILD_STATUS" -ne 0 ]; then
  echo "ERRO: o build do motor C# falhou (status $BUILD_STATUS). O log completo está em $LOG_FILE." >&2
  exit 1
fi

"$DOTNET" run --no-build --urls="http://127.0.0.1:5050" >> "$LOG_FILE" 2>&1 &
CS_PID=$!

echo "Aguardando o motor C# abrir a porta 5050…"
TIMEOUT=0
while ! nc -z 127.0.0.1 5050 2>/dev/null; do
  sleep 1
  TIMEOUT=$((TIMEOUT + 1))
  if [ "$TIMEOUT" -ge 30 ]; then
    echo "ERRO: o motor C# não subiu a tempo." >&2
    echo "Últimas linhas do log ($LOG_FILE):" >&2
    tail -n 10 "$LOG_FILE" >&2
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
