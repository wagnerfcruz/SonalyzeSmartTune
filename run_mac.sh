#!/bin/bash
# Resonalyze (Mac Edition) - Runner
# Este script inicia tanto o Backend (C# API) quanto o Frontend (React/Vite).

echo "======================================================="
echo "  Iniciando Resonalyze Next (CoreAudio Hybrid) no Mac  "
echo "======================================================="

echo "Limpando portas antigas..."
PIDS_5050=$(lsof -t -i:5050)
if [ ! -z "$PIDS_5050" ]; then kill -9 $PIDS_5050 2>/dev/null; fi

PIDS_5173=$(lsof -t -i:5173)
if [ ! -z "$PIDS_5173" ]; then kill -9 $PIDS_5173 2>/dev/null; fi
sleep 1

echo "Limpando cache do React..."
rm -rf frontend/node_modules/.vite 2>/dev/null

echo "Iniciando Motor DSP em C# (PortAudio)..."
cd /Users/wagnercruz/workspace/Resonalyze.Tauri/backend/Resonalyze.Api
# Build explicitly so we don't wait during run
~/.dotnet/dotnet build
~/.dotnet/dotnet run --no-build --urls="http://127.0.0.1:5050" > /tmp/resonalyze_api.log 2>&1 &
CS_PID=$!

echo "Aguardando o Motor C# conectar na porta 5050 (isso pode levar alguns segundos)..."
TIMEOUT=0
while ! nc -z 127.0.0.1 5050; do   
  sleep 1
  TIMEOUT=$((TIMEOUT+1))
  if [ $TIMEOUT -ge 30 ]; then
    echo "ERRO: O Motor C# demorou muito para iniciar ou falhou."
    echo "Últimas linhas do log do Motor:"
    tail -n 10 /tmp/resonalyze_api.log
    kill $CS_PID 2>/dev/null
    exit 1
  fi
done
echo "Motor C# Online e Estável!"

# 3. Abre o Frontend (Tauri Desktop App)
echo "Iniciando Interface Desktop (Tauri)..."
cd /Users/wagnercruz/workspace/Resonalyze.Tauri/frontend
npm run tauri dev &
TAURI_PID=$!

echo "======================================================="
echo " APP RODANDO! Aperte CTRL+C nesta janela para desligar."
echo "======================================================="

# Quando o usuário apertar CTRL+C, mata os dois servidores
trap "echo 'Desligando...'; kill -9 $CS_PID 2>/dev/null; kill -9 $TAURI_PID 2>/dev/null; exit" INT TERM
wait $CS_PID $TAURI_PID
