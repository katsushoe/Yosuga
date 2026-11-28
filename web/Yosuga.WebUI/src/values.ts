// Conversion between the API value representation and editor text.
import type { DataType, Field, FilterOp, Value } from './api';

const pad = (n: number) => String(n).padStart(2, '0');

/** UTC ISO string → value for <input type="datetime-local"> in the PC's local time zone. */
export function utcToLocalInput(utc: string): string {
  const d = new Date(utc);
  if (Number.isNaN(d.getTime())) return '';
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}:${pad(d.getSeconds())}`;
}

/** Local datetime-local value → UTC ISO string with Z. */
export function localInputToUtc(local: string): string | null {
  const d = new Date(local);
  return Number.isNaN(d.getTime()) ? null : d.toISOString();
}

export function formatTimestamp(utc: string): string {
  const d = new Date(utc);
  return Number.isNaN(d.getTime()) ? utc : d.toLocaleString();
}

/** Human readable cell text. */
export function displayValue(field: Field, value: Value): string {
  if (value === null || value === undefined) return '';
  switch (field.data_type) {
    case 'Boolean': return value ? '✓' : '✗';
    case 'DateTime': return typeof value === 'string' ? formatTimestamp(value) : '';
    case 'SingleSelect': return field.options.find(o => o.id === value)?.name ?? '';
    case 'MultiSelect':
      return Array.isArray(value)
        ? value.map(id => field.options.find(o => o.id === id)?.name ?? '').filter(Boolean).join(', ')
        : '';
    default: return String(value);
  }
}

/** Editor draft state. Text-like editors use strings; selects use IDs. */
export type Draft = string | string[];

export function toDraft(type: DataType, value: Value): Draft {
  if (value === null || value === undefined) return type === 'MultiSelect' ? [] : '';
  if (type === 'MultiSelect') return Array.isArray(value) ? value : [];
  if (type === 'Boolean') return value ? 'true' : 'false';
  if (type === 'DateTime' && typeof value === 'string') return utcToLocalInput(value);
  return String(value);
}

export type Parsed = { ok: true; value: Value } | { ok: false; message: string };

const INTEGER = /^[+-]?\d+$/;
const DECIMAL = /^[+-]?(\d+(\.\d*)?|\.\d+)$/;

/** Converts editor text to an API value. An empty editor clears the value (null). */
export function fromDraft(type: DataType, draft: Draft): Parsed {
  if (type === 'MultiSelect') {
    const ids = Array.isArray(draft) ? draft : [];
    return { ok: true, value: ids.length === 0 ? null : ids };
  }
  const text = Array.isArray(draft) ? '' : draft;
  if (type === 'Text' || type === 'LongText') return { ok: true, value: text === '' ? null : text };
  const trimmed = text.trim();
  if (trimmed === '') return { ok: true, value: null };
  switch (type) {
    case 'Integer':
      return INTEGER.test(trimmed) ? { ok: true, value: trimmed } : { ok: false, message: '整数を入力してください。' };
    case 'Decimal':
      return DECIMAL.test(trimmed) ? { ok: true, value: trimmed } : { ok: false, message: '小数を指数表記なしで入力してください。' };
    case 'Boolean': return { ok: true, value: trimmed === 'true' };
    case 'Date':
      return /^\d{4}-\d{2}-\d{2}$/.test(trimmed) ? { ok: true, value: trimmed } : { ok: false, message: '日付を入力してください。' };
    case 'DateTime': {
      const utc = localInputToUtc(trimmed);
      return utc ? { ok: true, value: utc } : { ok: false, message: '日時を入力してください。' };
    }
    default: return { ok: true, value: trimmed };
  }
}

export function sameValue(a: Value, b: Value): boolean {
  return JSON.stringify(a ?? null) === JSON.stringify(b ?? null);
}

export const OPERATORS: Record<DataType, FilterOp[]> = {
  Text: ['contains', 'not_contains', 'eq', 'ne'],
  LongText: ['contains', 'not_contains', 'eq', 'ne'],
  URL: ['contains', 'not_contains', 'eq', 'ne'],
  Email: ['contains', 'not_contains', 'eq', 'ne'],
  Integer: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte'],
  Decimal: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte'],
  Date: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte'],
  DateTime: ['eq', 'ne', 'gt', 'gte', 'lt', 'lte'],
  Boolean: ['eq', 'ne'],
  SingleSelect: ['eq', 'ne'],
  MultiSelect: ['contains', 'not_contains', 'eq', 'ne'],
};

export const OPERATOR_LABEL: Record<FilterOp, string> = {
  eq: '＝', ne: '≠', gt: '＞', gte: '≧', lt: '＜', lte: '≦', contains: '含む', not_contains: '含まない',
};

export const TYPE_LABEL: Record<DataType, string> = {
  Text: 'テキスト', LongText: '長文テキスト', Integer: '整数', Decimal: '小数', Boolean: '真偽値',
  Date: '日付', DateTime: '日時', SingleSelect: '単一選択', MultiSelect: '複数選択', URL: 'URL', Email: 'メール',
};
