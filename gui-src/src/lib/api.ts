/** Calls the local C# server. Errors carry the server's message. */
export async function api<T = unknown>(url: string, options?: RequestInit): Promise<T> {
  const response = await fetch(url, options);
  const isJson = (response.headers.get('content-type') || '').includes('json');
  const body = isJson ? await response.json() : null;
  if (!response.ok) throw new Error(body?.error || `${response.status} ${response.statusText}`);
  return body as T;
}

export function postJson<T = unknown>(url: string, data?: unknown): Promise<T> {
  return api<T>(url, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: data === undefined ? undefined : JSON.stringify(data),
  });
}

/** Like api(), but reports how much of the response has arrived: big MIDI files make tens of MB of notes. */
export async function fetchJsonWithProgress<T>(url: string, onProgress: (received: number, total: number) => void): Promise<T> {
  const response = await fetch(url);
  const total = Number(response.headers.get('content-length')) || 0;
  if (!response.ok || !response.body) {
    const body = await response.json().catch(() => null);
    throw new Error(body?.error || `${response.status} ${response.statusText}`);
  }

  const reader = response.body.getReader();
  const chunks: Uint8Array[] = [];
  let received = 0;
  onProgress(0, total);
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    chunks.push(value);
    received += value.length;
    onProgress(received, total);
  }

  const bytes = new Uint8Array(received);
  let offset = 0;
  for (const chunk of chunks) {
    bytes.set(chunk, offset);
    offset += chunk.length;
  }
  return JSON.parse(new TextDecoder().decode(bytes)) as T;
}

/** Uploads with XMLHttpRequest, because fetch cannot report upload progress for large videos. */
export function uploadWithProgress<T>(url: string, file: File, onProgress: (fraction: number) => void): Promise<T> {
  return new Promise((resolve, reject) => {
    const request = new XMLHttpRequest();
    request.open('POST', url);
    request.upload.onprogress = event => {
      if (event.lengthComputable) onProgress(event.loaded / event.total);
    };
    request.onload = () => {
      let body: { error?: string } | null = null;
      try { body = JSON.parse(request.responseText); } catch { /* not JSON */ }
      if (request.status >= 200 && request.status < 300) resolve(body as T);
      else reject(new Error(body?.error || `${request.status} ${request.statusText}`));
    };
    request.onerror = () => reject(new Error('Upload failed.'));
    request.send(file);
  });
}

export const megabytes = (bytes: number) => `${(bytes / 1048576).toFixed(1)} MB`;
