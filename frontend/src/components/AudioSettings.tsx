import React, { useState, useEffect } from 'react';
import { fetch as tauriFetch } from '@tauri-apps/api/http';

export interface ActiveAudioSummary {
  inName: string;
  outName: string;
  maxInChannels: number;
  maxOutChannels: number;
}

export function AudioSettings({
  inDevice,
  setInDevice,
  outDevice,
  setOutDevice,
  micChan,
  setMicChan,
  loopChan,
  setLoopChan,
  outChan,
  setOutChan,
  onSummaryChange
}: {
  inDevice: number;
  setInDevice: (id: number) => void;
  outDevice: number;
  setOutDevice: (id: number) => void;
  micChan: number;
  setMicChan: (ch: number) => void;
  loopChan: number;
  setLoopChan: (ch: number) => void;
  outChan: number;
  setOutChan: (ch: number) => void;
  onSummaryChange?: (summary: ActiveAudioSummary) => void;
}) {
  const [devices, setDevices] = useState<{ inputs: any[]; outputs: any[] }>({ inputs: [], outputs: [] });
  const [loading, setLoading] = useState(true);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);
  const [retryCount, setRetryCount] = useState(0);

  const resolveBestDevices = (
    inputs: any[],
    outputs: any[],
    currentIn: number,
    currentOut: number,
    forceRefresh: boolean
  ) => {
    // Look for a multi-channel full-duplex USB interface (same name in inputs & outputs with >=2 input channels, e.g. AudioBox Go)
    const fullDuplexInterface = inputs.find(
      (inp: any) =>
        Number(inp.maxChannels) >= 2 &&
        outputs.some((out: any) => out.name === inp.name && Number(out.maxChannels) >= 2)
    );
    const matchingFullDuplexOut = fullDuplexInterface
      ? outputs.find((out: any) => out.name === fullDuplexInterface.name)
      : null;

    let nextIn = currentIn;
    let nextOut = currentOut;

    const inExists = inputs.some((x: any) => x.id === currentIn);
    const outExists = outputs.some((x: any) => x.id === currentOut);

    if (forceRefresh && fullDuplexInterface && matchingFullDuplexOut) {
      nextIn = fullDuplexInterface.id;
      nextOut = matchingFullDuplexOut.id;
    } else {
      if (!inExists) {
        if (fullDuplexInterface) {
          nextIn = fullDuplexInterface.id;
        } else {
          const defIn = inputs.find((x: any) => x.isDefault) || inputs[0];
          if (defIn) nextIn = defIn.id;
        }
      }
      if (!outExists) {
        if (matchingFullDuplexOut) {
          nextOut = matchingFullDuplexOut.id;
        } else {
          const defOut = outputs.find((x: any) => x.isDefault) || outputs[0];
          if (defOut) nextOut = defOut.id;
        }
      }
    }

    if (nextIn !== currentIn && nextIn !== -1) setInDevice(nextIn);
    if (nextOut !== currentOut && nextOut !== -1) setOutDevice(nextOut);

    const activeInObj = inputs.find((x: any) => x.id === nextIn) || inputs[0];
    const activeOutObj = outputs.find((x: any) => x.id === nextOut) || outputs[0];

    if (activeInObj) {
      const maxIn = Number(activeInObj.maxChannels) || 1;
      if (maxIn >= 2) {
        const nextMic = micChan >= 0 && micChan < maxIn ? micChan : 0;
        if (nextMic !== micChan) setMicChan(nextMic);
        if (loopChan === -1 || loopChan >= maxIn || loopChan === nextMic) {
          setLoopChan(nextMic === 0 ? 1 : 0);
        }
      } else {
        setMicChan(0);
        setLoopChan(-1);
      }
    }

    if (activeOutObj) {
      const maxOut = Number(activeOutObj.maxChannels) || 2;
      if (maxOut >= 2 && (outChan >= maxOut || forceRefresh)) {
        setOutChan(-1); // Out 1 + 2 (Dual: Saída 1 Carro + Saída 2 Loopback)
      } else if (maxOut === 1) {
        setOutChan(0);
      }
    }
  };

  const loadDevices = async (isRetry = false, attempt = 1, forceRefresh = false) => {
    if (!isRetry) setLoading(true);
    setErrorMsg(null);

    try {
      const url = `http://127.0.0.1:5050/api/audiodevice/devices?cb=${Date.now()}${forceRefresh ? '&refresh=true' : ''}`;
      let d: any = null;
      try {
        const response = await tauriFetch(url, {
          method: 'GET',
          timeout: 5
        });
        if (!response.ok) {
          throw new Error(`API returned HTTP ${response.status}`);
        }
        d = response.data;
      } catch {
        const webResp = await window.fetch(url);
        if (!webResp.ok) {
          throw new Error(`API returned HTTP ${webResp.status}`);
        }
        d = await webResp.json();
      }

      if (d && d.success) {
        const inputs = Array.isArray(d.inputs) ? d.inputs : [];
        const outputs = Array.isArray(d.outputs) ? d.outputs : [];
        setDevices({ inputs, outputs });
        resolveBestDevices(inputs, outputs, inDevice, outDevice, forceRefresh);
        setLoading(false);
      } else {
        throw new Error('Invalid format from API');
      }
    } catch (e: any) {
      console.error(e);
      const errMsg = e.message || JSON.stringify(e);

      if (attempt < 10 && !forceRefresh) {
        setRetryCount(attempt);
        setTimeout(() => loadDevices(true, attempt + 1, false), 1000);
      } else {
        setErrorMsg(errMsg);
        setLoading(false);
      }
    }
  };

  useEffect(() => {
    loadDevices(false, 1, false);
  }, []);

  useEffect(() => {
    if (devices.inputs.length === 0 && devices.outputs.length === 0) return;

    const inDev = devices.inputs.find((x: any) => x.id === inDevice) || devices.inputs[0];
    if (inDev) {
      if (inDev.id !== inDevice) {
        setInDevice(inDev.id);
      }
      const maxIn = Number(inDev.maxChannels) || 1;
      const safeMic = micChan >= maxIn || micChan < 0 ? 0 : micChan;
      if (safeMic !== micChan) {
        setMicChan(safeMic);
      }
      if (maxIn <= 1) {
        if (loopChan !== -1) setLoopChan(-1);
      } else if (loopChan >= maxIn || loopChan === safeMic) {
        setLoopChan(safeMic === 0 ? 1 : 0);
      }
    }

    const outDev = devices.outputs.find((x: any) => x.id === outDevice) || devices.outputs[0];
    if (outDev) {
      if (outDev.id !== outDevice) {
        setOutDevice(outDev.id);
      }
      const maxOut = Number(outDev.maxChannels) || 2;
      if (maxOut <= 1 && outChan !== 0) {
        setOutChan(0);
      } else if (outChan >= maxOut) {
        setOutChan(maxOut >= 2 ? -1 : 0);
      }
    }

    if (onSummaryChange) {
      onSummaryChange({
        inName: inDev?.name || 'Sem Entrada',
        outName: outDev?.name || 'Sem Saída',
        maxInChannels: Number(inDev?.maxChannels) || 1,
        maxOutChannels: Number(outDev?.maxChannels) || 2
      });
    }
  }, [inDevice, outDevice, devices, micChan, loopChan, outChan]);

  const handleSelectOutDevice = (newOutId: number) => {
    setOutDevice(newOutId);
    const selectedOut = devices.outputs.find((x: any) => x.id === newOutId);
    if (selectedOut) {
      const maxOut = Number(selectedOut.maxChannels) || 2;
      if (maxOut >= 2 && outChan >= maxOut) {
        setOutChan(-1);
      }
      // If there is a matching input device with the same name (e.g. AudioBox Go), pair it automatically
      const matchingIn = devices.inputs.find((x: any) => x.name === selectedOut.name);
      if (matchingIn && matchingIn.id !== inDevice) {
        setInDevice(matchingIn.id);
        if (Number(matchingIn.maxChannels) >= 2) {
          setMicChan(0);
          setLoopChan(1);
        }
      }
    }
  };

  const handleSelectInDevice = (newInId: number) => {
    setInDevice(newInId);
    const selectedIn = devices.inputs.find((x: any) => x.id === newInId);
    if (selectedIn) {
      const maxIn = Number(selectedIn.maxChannels) || 1;
      if (maxIn >= 2) {
        setMicChan(0);
        setLoopChan(1);
      } else {
        setMicChan(0);
        setLoopChan(-1);
      }
      // If there is a matching output device with the same name (e.g. AudioBox Go), pair it automatically
      const matchingOut = devices.outputs.find((x: any) => x.name === selectedIn.name);
      if (matchingOut && matchingOut.id !== outDevice) {
        setOutDevice(matchingOut.id);
        if (Number(matchingOut.maxChannels) >= 2) {
          setOutChan(-1);
        }
      }
    }
  };

  const getChannels = (deviceId: number, isInput: boolean) => {
    const list = isInput ? devices.inputs : devices.outputs;
    const dev = list.find((x) => x.id === deviceId) || list.find((x) => x.isDefault) || list[0];
    if (!dev) return isInput ? [0] : [0, 1];
    const count = Math.max(1, Number(dev.maxChannels) || (isInput ? 1 : 2));
    return Array.from({ length: count }, (_, i) => i);
  };

  if (loading) {
    return (
      <div style={{ fontSize: '11px', color: '#888', padding: '10px' }}>
        ⏳ Conectando ao Motor DSP... {retryCount > 0 ? `(Tentativa ${retryCount}/10)` : ''}
      </div>
    );
  }

  if (errorMsg) {
    return (
      <div style={{ fontSize: '12px', color: '#f44336', padding: '10px', border: '1px solid #f44336', borderRadius: '4px' }}>
        <strong>❌ Erro de Comunicação com a Placa de Som</strong>
        <br />
        O motor de processamento (Backend) falhou ou não respondeu.
        <br />
        <em>Detalhe técnico: {errorMsg}</em>
      </div>
    );
  }

  const outChannels = getChannels(outDevice, false);
  const inChannels = getChannels(inDevice, true);

  return (
    <fieldset style={{ marginBottom: '4px', fontSize: '12px', border: '1px solid #334155', borderRadius: '6px', padding: '10px' }}>
      <legend style={{ color: '#38bdf8', fontWeight: 'bold', padding: '0 6px' }}>
        🎛️ Interface de Áudio & Roteamento Loopback (Mac CoreAudio)
      </legend>
      <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '12px' }}>
        {/* Output */}
        <div>
          <div style={{ marginBottom: '8px' }}>
            <label style={{ display: 'block', color: '#ccc', marginBottom: '3px', fontWeight: 600 }}>Playback Device (Saída)</label>
            <select
              className="dark-select"
              style={{ width: '100%', padding: '5px 6px' }}
              value={outDevice}
              onChange={(e) => handleSelectOutDevice(Number(e.target.value))}
            >
              {devices.outputs.map((o: any) => (
                <option key={o.id} value={o.id}>
                  {o.name} ({o.maxChannels} ch)
                </option>
              ))}
            </select>
          </div>
          <div>
            <label style={{ display: 'block', color: '#ccc', marginBottom: '3px', fontWeight: 600 }}>Output Channel (Canal de Saída)</label>
            <select
              className="dark-select"
              style={{ width: '100%', padding: '5px 6px' }}
              value={outChan}
              onChange={(e) => setOutChan(Number(e.target.value))}
            >
              {outChannels.length >= 2 && (
                <option value={-1}>Out 1 + 2 (Saída 1 Carro + Saída 2 Loopback)</option>
              )}
              {outChannels.map((c) => (
                <option key={c} value={c}>
                  Output {c + 1} {c === 0 ? '(Left / Out 1)' : c === 1 ? '(Right / Out 2)' : ''}
                </option>
              ))}
            </select>
          </div>
        </div>

        {/* Input */}
        <div>
          <div style={{ marginBottom: '8px' }}>
            <label style={{ display: 'block', color: '#ccc', marginBottom: '3px', fontWeight: 600 }}>Recording Device (Entrada)</label>
            <select
              className="dark-select"
              style={{ width: '100%', padding: '5px 6px' }}
              value={inDevice}
              onChange={(e) => handleSelectInDevice(Number(e.target.value))}
            >
              {devices.inputs.map((i: any) => (
                <option key={i.id} value={i.id}>
                  {i.name} ({i.maxChannels} ch)
                </option>
              ))}
            </select>
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: '8px' }}>
            <div>
              <label style={{ display: 'block', color: '#ccc', marginBottom: '3px', fontWeight: 600 }}>Mic Channel</label>
              <select
                className="dark-select"
                style={{ width: '100%', padding: '5px 6px' }}
                value={micChan}
                onChange={(e) => {
                  const nextMic = Number(e.target.value);
                  setMicChan(nextMic);
                  if (loopChan === nextMic) {
                    setLoopChan(inChannels.length > 1 ? (nextMic === 0 ? 1 : 0) : -1);
                  }
                }}
              >
                {inChannels.map((c) => (
                  <option key={c} value={c}>
                    In {c + 1}
                  </option>
                ))}
              </select>
            </div>
            <div>
              <label style={{ display: 'block', color: '#ccc', marginBottom: '3px', fontWeight: 600 }}>Loopback (Ref)</label>
              <select
                className="dark-select"
                style={{ width: '100%', padding: '5px 6px' }}
                value={loopChan}
                onChange={(e) => setLoopChan(Number(e.target.value))}
              >
                <option value={-1}>None (Sem Loopback)</option>
                {inChannels
                  .filter((c) => c !== micChan)
                  .map((c) => (
                    <option key={c} value={c}>
                      In {c + 1}
                    </option>
                  ))}
              </select>
            </div>
          </div>
        </div>

        <button
          className="btn-secondary"
          style={{ marginTop: '4px', width: '100%', fontSize: '11.5px', padding: '7px', gridColumn: '1 / -1', fontWeight: 'bold' }}
          onClick={(e) => {
            e.preventDefault();
            loadDevices(false, 1, true);
          }}
        >
          🔄 Atualizar Hardware (Rescan USB / CoreAudio)
        </button>

        {loopChan === -1 ? (
          <div
            style={{
              gridColumn: '1 / -1',
              fontSize: '11px',
              color: '#f59e0b',
              background: 'rgba(245, 158, 11, 0.1)',
              border: '1px solid rgba(245, 158, 11, 0.3)',
              borderRadius: '4px',
              padding: '7px 9px',
              lineHeight: 1.4
            }}
          >
            <strong>⚠️ Sem Loopback Físico (None):</strong> Dispositivos de apenas 1 canal (como o microfone interno do Mac) não possuem 2ª entrada para o cabo de referência temporal. Conecte sua interface 2 canais (ex: <strong>AudioBox Go</strong>) com cabo da <strong>Saída 2 → Entrada 2 (In 2)</strong>.
          </div>
        ) : (
          <div
            style={{
              gridColumn: '1 / -1',
              fontSize: '11px',
              color: '#4ade80',
              background: 'rgba(74, 222, 128, 0.08)',
              border: '1px solid rgba(74, 222, 128, 0.25)',
              borderRadius: '4px',
              padding: '6px 9px',
              lineHeight: 1.4
            }}
          >
            ✅ <strong>Loopback Ativo (Mic: In {micChan + 1} | Ref: In {loopChan + 1}):</strong> Referência temporal H1 exata com compensação automática de latência do DAC/ADC.
          </div>
        )}
        <div style={{ gridColumn: '1 / -1', fontSize: '10.5px', color: '#94a3b8', lineHeight: 1.35 }}>
          💡 <strong>Dica AudioBox Go / Interfaces 2x2:</strong> Com <em>Out 1 + 2</em> selecionado, o sinal do Sweep sai simultaneamente na <strong>Saída 1</strong> (ligue na entrada do DSP do carro) e na <strong>Saída 2</strong> (ligue com um cabo P10/TRS na <strong>Entrada 2 / Line In 2</strong> para o Loopback).
        </div>
      </div>
    </fieldset>
  );
}
