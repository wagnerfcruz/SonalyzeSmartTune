#!/bin/bash
# Resonalyze (Mac Edition) - Runner
# Este script inicia tanto o Backend (C# API) quanto o Frontend (React/Vite).

echo "======================================================="
echo "  Iniciando Resonalyze Next (CoreAudio Hybrid) no Mac  "
echo "======================================================="

# 1. Mata processos anteriores de forma amigável para não travar a Placa de Som do Mac (CoreAudio)
# 1. Mata processos anteriores de forma amigável para não travar a Placa de Som do Mac (CoreAudio)
echo "Limpando portas antigas..."
PIDS_5050=$(lsof -t -i:5050)
if [ ! -z "$PIDS_5050" ]; then kill -9 $PIDS_5050 2>/dev/null; fi

PIDS_5173=$(lsof -t -i:5173)
if [ ! -z "$PIDS_5173" ]; then kill -9 $PIDS_5173 2>/dev/null; fi
sleep 1

# 2. Inicia a API C# no Background
echo "Iniciando Motor DSP em C# (PortAudio)..."
cd /Users/wagnercruz/workspace/Resonalyze.Tauri/backend/Resonalyze.Api
~/.dotnet/dotnet run --urls="http://localhost:5050" > /tmp/resonalyze_api.log 2>&1 &
CS_PID=$!

# Espera 3 segundinhos para a API subir
sleep 3

# 3. Abre o Frontend (Tauri Desktop App)
echo "Iniciando Interface Desktop (Tauri)..."
cd /Users/wagnercruz/workspace/Resonalyze.Tauri/frontend
npm run tauri dev &
TAURI_PID=$!

echo "======================================================="
echo " APP RODANDO! Aperte CTRL+C nesta janela para desligar."
echo "======================================================="

# Quando o usuário apertar CTRL+C, mata os dois servidores
trap "echo 'Desligando...'; kill $CS_PID; kill $TAURI_PID; exit" INT TERM
wait $CS_PID $TAURI_PID
