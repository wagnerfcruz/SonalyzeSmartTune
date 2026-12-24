/** Mono samples at the file's own rate, plus the base64 form the API reads. */
export interface MonoAudio { samples: Float32Array; sampleRate: number }

/** Little-endian float32 in base64, encoded in chunks so a long take does not overflow the call stack. */
export function toFloat32Base64(samples: Float32Array): string {
  const bytes = new Uint8Array(samples.buffer, samples.byteOffset, samples.byteLength);
  let binary = '';
  for (let i = 0; i < bytes.length; i += 0x8000) binary += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(binary);
}

/** The sample rate a WAV header declares, or null when it is not a WAV. Decoding at any other rate would resample. */
export function wavSampleRate(buffer: ArrayBuffer): number | null {
  if (buffer.byteLength < 28) return null;
  const view = new DataView(buffer);
  const text = (at: number) => String.fromCharCode(...new Uint8Array(buffer, at, 4));
  if (text(0) !== 'RIFF' || text(8) !== 'WAVE') return null;
  for (let at = 12; at + 16 <= buffer.byteLength;) {
    const size = view.getUint32(at + 4, true);
    if (text(at) === 'fmt ') return view.getUint32(at + 12, true);
    at += 8 + size + (size % 2);
  }
  return null;
}

export async function readWav(file: File): Promise<MonoAudio> {
  const buffer = await file.arrayBuffer();
  const sampleRate = wavSampleRate(buffer);
  if (sampleRate === null) throw new Error('Escolha um arquivo WAV.');
  const decoded = await new OfflineAudioContext(1, 1, sampleRate).decodeAudioData(buffer);
  return { samples: decoded.getChannelData(0), sampleRate };
}

/** Records the microphone raw, without the browser's voice processing, reporting the level of each block in dBFS. */
export async function recordMicrophone(onLevel: (dbfs: number) => void): Promise<{ stop: () => Promise<MonoAudio> }> {
  const stream = await navigator.mediaDevices.getUserMedia({
    audio: { echoCancellation: false, noiseSuppression: false, autoGainControl: false }
  });
  const context = new AudioContext();
  const source = context.createMediaStreamSource(stream);
  // shortcut: ScriptProcessor is deprecated but needs no separate worklet file; move to AudioWorklet if a WebView drops it.
  const node = context.createScriptProcessor(8192, 1, 1);
  const blocks: Float32Array[] = [];
  node.onaudioprocess = event => {
    const block = new Float32Array(event.inputBuffer.getChannelData(0));
    blocks.push(block);
    let power = 0;
    for (const value of block) power += value * value;
    onLevel(10 * Math.log10(power / block.length + 1e-12));
  };
  source.connect(node);
  node.connect(context.destination);
  return {
    stop: async () => {
      node.onaudioprocess = null;
      stream.getTracks().forEach(track => track.stop());
      const { sampleRate } = context;
      await context.close();
      const samples = new Float32Array(blocks.reduce((total, block) => total + block.length, 0));
      let at = 0;
      for (const block of blocks) { samples.set(block, at); at += block.length; }
      return { samples, sampleRate };
    }
  };
}
