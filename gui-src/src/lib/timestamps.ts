// The timestamps file: one start time (seconds) per recorded note, a semitone apart, text after # is a comment.
// Detection writes "1.234  # D4  (check: ...)" lines and "# MISSING D#4: put its start time here" for notes it
// could not find. The GUI shows the file as one row per note and writes it back in the same format.

export type RowStatus = 'ok' | 'check' | 'missing' | 'error';

export interface TimestampRow {
  kind: 'note' | 'missing' | 'comment';
  time: string;
  comment: string;
}

export interface TimestampDoc {
  header: string[];
  rows: TimestampRow[];
}

export function parseTimestampDoc(text: string): TimestampDoc {
  const header: string[] = [];
  const rows: TimestampRow[] = [];
  for (const line of text.replace(/\r/g, '').split('\n')) {
    const hash = line.indexOf('#');
    const code = hash === -1 ? line : line.slice(0, hash);
    const comment = hash === -1 ? '' : line.slice(hash + 1).trim();
    const tokens = code.split(/[,;\s]+/).filter(Boolean);
    if (tokens.length) {
      tokens.forEach((token, k) => rows.push({ kind: 'note', time: token, comment: k === tokens.length - 1 ? comment : '' }));
    } else if (/^MISSING\b/i.test(comment)) {
      rows.push({ kind: 'missing', time: '', comment: comment.replace(/^MISSING\s*/i, '') });
    } else if (comment) {
      if (rows.length === 0) header.push(comment);
      else rows.push({ kind: 'comment', time: '', comment });
    }
  }
  return { header, rows };
}

export function serializeTimestampDoc(doc: TimestampDoc): string {
  const lines = doc.header.map(line => `# ${line}`);
  for (const row of doc.rows) {
    if (row.kind === 'comment') lines.push(`# ${row.comment}`);
    else if (row.kind === 'missing' || row.time.trim() === '') lines.push(`# MISSING ${row.comment}`.trimEnd());
    else lines.push(row.comment ? `${row.time.trim()}  # ${row.comment}` : row.time.trim());
  }
  return lines.join('\n') + '\n';
}

/** The note rows (no comment lines), each with its status. Missing rows count as notes: they still need a time. */
export function noteRows(doc: TimestampDoc) {
  const result: { row: TimestampRow; rowIndex: number; status: RowStatus; message: string }[] = [];
  let previous = -Infinity;
  doc.rows.forEach((row, rowIndex) => {
    if (row.kind === 'comment') return;
    let status: RowStatus = 'ok';
    let message = '';
    if (row.kind === 'missing' || row.time.trim() === '') {
      status = 'missing';
      message = 'Not found: enter the start time of this note.';
    } else {
      const value = Number(row.time);
      if (!Number.isFinite(value)) {
        status = 'error';
        message = `'${row.time}' is not a number (use a dot as decimal separator).`;
      } else if (value <= previous) {
        status = 'error';
        message = 'Must be later than the note before.';
      } else {
        previous = value;
        const check = /check:\s*([^)]*)/i.exec(row.comment);
        if (check) {
          status = 'check';
          message = `Listen to this one: ${check[1]}`;
        }
      }
    }
    result.push({ row, rowIndex, status, message });
  });
  return result;
}

/** Parses like the server does. Returns { values } or { error }. */
export function parseTimestampValues(text: string): { values: number[]; error?: string } {
  const values: number[] = [];
  const withoutComments = text.split('\n').map(line => line.split('#')[0]).join('\n');
  for (const token of withoutComments.split(/[,;\s]+/).filter(Boolean)) {
    const value = Number(token);
    if (!Number.isFinite(value)) return { values, error: `Timestamp #${values.length + 1} is not a number: '${token}'` };
    if (values.length && value <= values[values.length - 1]) {
      return { values, error: `Timestamp #${values.length + 1} (${value}s) must be later than #${values.length} (${values[values.length - 1]}s)` };
    }
    values.push(value);
  }
  return { values };
}

export const countMissing = (text: string) => (text.match(/^\s*#\s*MISSING/gm) || []).length;
