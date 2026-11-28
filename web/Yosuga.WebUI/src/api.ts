// Typed client for the Yosuga Web API v1 (see api-v1.schema.json).

export type DataType =
  | 'Text' | 'LongText' | 'Integer' | 'Decimal' | 'Boolean' | 'Date' | 'DateTime'
  | 'SingleSelect' | 'MultiSelect' | 'URL' | 'Email';

export const DATA_TYPES: DataType[] = [
  'Text', 'LongText', 'Integer', 'Decimal', 'Boolean', 'Date', 'DateTime',
  'SingleSelect', 'MultiSelect', 'URL', 'Email',
];

export type Value = string | boolean | string[] | null;
export type Values = Record<string, Value>;
export type SortKey = string; // Field ID, 'created_at' or 'updated_at'
export interface Sort { key: SortKey; direction: 'asc' | 'desc' }
export type FilterOp = 'eq' | 'ne' | 'gt' | 'gte' | 'lt' | 'lte' | 'contains' | 'not_contains';
export interface Filter { field_id: string; op: FilterOp; value: Value }
export interface Option { id: string; name: string }

export interface Collection {
  id: string; name: string; description: string; default_sort: Sort;
  created_at: string; updated_at: string;
}

export interface Field {
  id: string; collection_id: string; name: string; description: string; required: boolean;
  default_value: Value; data_type: DataType; options: Option[];
}

export interface RecordItem {
  id: string; collection_id: string; values: Values; created_at: string; updated_at: string;
}

export interface Page { items: RecordItem[]; offset: number; limit: number; next_offset: number | null }

export interface ViewColumn { key: SortKey; width: number; visible: boolean }
export type PageSize = 25 | 50 | 100 | 200;
export const PAGE_SIZES: PageSize[] = [25, 50, 100, 200];
export interface View {
  columns: ViewColumn[]; sort: Sort | null; keyword: string; filters: Filter[]; page_size: PageSize;
}

export class ApiError extends Error {
  constructor(public readonly status: number, public readonly code: string) {
    super(code);
  }
}

const base = '/api/v1';
const enc = encodeURIComponent;

async function call<T>(method: string, path: string, body?: unknown): Promise<T> {
  let response: Response;
  try {
    response = await fetch(base + path, {
      method,
      headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
  } catch {
    throw new ApiError(0, 'NETWORK_ERROR');
  }
  let payload: { success?: boolean; data?: T; error?: { code: string } | null } | null = null;
  try {
    payload = await response.json();
  } catch {
    // Middleware rejections (403/503) have no JSON body.
  }
  if (!response.ok || !payload?.success) {
    const fallback = response.status === 503 ? 'SERVER_UNAVAILABLE' : response.status === 403 ? 'FORBIDDEN' : 'UNKNOWN_ERROR';
    throw new ApiError(response.status, payload?.error?.code ?? fallback);
  }
  return payload.data as T;
}

const c = (id: string) => `/collections/${enc(id)}`;
const f = (cid: string, fid: string) => `${c(cid)}/fields/${enc(fid)}`;

export const api = {
  listCollections: () => call<Collection[]>('GET', '/collections'),
  createCollection: (name: string, description: string) =>
    call<Collection>('POST', '/collections', { name, description }),
  updateCollection: (id: string, patch: { name?: string; description?: string; default_sort?: Sort }) =>
    call<Collection>('PATCH', c(id), patch),
  deleteCollection: (id: string) => call<{ id: string }>('DELETE', c(id)),
  reorderCollections: (ids: string[]) => call<{ ids: string[] }>('PUT', '/collections/order', { ids }),

  listFields: (cid: string) => call<Field[]>('GET', `${c(cid)}/fields`),
  createField: (cid: string, input: {
    name: string; description?: string; required?: boolean; default_value?: Value;
    data_type: DataType; option_names?: string[];
  }) => call<Field>('POST', `${c(cid)}/fields`, input),
  updateField: (cid: string, fid: string, patch: {
    name?: string; description?: string; required?: boolean; default_value?: Value;
  }) => call<Field>('PATCH', f(cid, fid), patch),
  deleteField: (cid: string, fid: string) => call<{ id: string }>('DELETE', f(cid, fid)),
  reorderFields: (cid: string, ids: string[]) => call<{ ids: string[] }>('PUT', `${c(cid)}/fields/order`, { ids }),

  createOption: (cid: string, fid: string, name: string) =>
    call<Option>('POST', `${f(cid, fid)}/options`, { name }),
  updateOption: (cid: string, fid: string, oid: string, name: string) =>
    call<Option>('PATCH', `${f(cid, fid)}/options/${enc(oid)}`, { name }),
  deleteOption: (cid: string, fid: string, oid: string) =>
    call<{ id: string }>('DELETE', `${f(cid, fid)}/options/${enc(oid)}`),
  reorderOptions: (cid: string, fid: string, ids: string[]) =>
    call<{ ids: string[] }>('PUT', `${f(cid, fid)}/options/order`, { ids }),

  createRecord: (cid: string, values: Values) => call<RecordItem>('POST', `${c(cid)}/records`, { values }),
  updateRecord: (cid: string, rid: string, values: Values) =>
    call<RecordItem>('PATCH', `${c(cid)}/records/${enc(rid)}`, { values }),
  deleteRecord: (cid: string, rid: string) => call<{ id: string }>('DELETE', `${c(cid)}/records/${enc(rid)}`),
  queryRecords: (cid: string, q: {
    offset: number; limit: number; sort: Sort | null; keyword: string; filters: Filter[];
  }) => {
    const paging: { offset: number; limit: number; sort?: Sort } = { offset: q.offset, limit: q.limit };
    if (q.sort) paging.sort = q.sort;
    return q.keyword.trim() === '' && q.filters.length === 0
      ? call<Page>('POST', `${c(cid)}/records/list`, paging)
      : call<Page>('POST', `${c(cid)}/records/search`, { ...paging, keyword: q.keyword, filters: q.filters });
  },

  getView: (cid: string) => call<View>('GET', `${c(cid)}/view`),
  setView: (cid: string, view: View) => call<View>('PUT', `${c(cid)}/view`, { view }),
};

const ERROR_TEXT: Record<string, string> = {
  NETWORK_ERROR: 'サーバーに接続できません。Yosugaが起動しているか確認してください。',
  SERVER_UNAVAILABLE: 'サーバーが停止処理中か、DBのロック待ちが満了しました。少し待って再試行してください。',
  SERVER_PAUSED: 'サーバーは一時停止中です。',
  DATABASE_LOCK_TIMEOUT: 'DBのロック待ちが満了しました。再試行してください。',
  FORBIDDEN: 'この接続元からの操作は許可されていません。',
  INVALID_ARGUMENT: '入力内容が正しくありません。',
  FIELD_VALIDATION_FAILED: '値がFieldの型または制約に合いません。',
  REQUIRED_VALUE_WOULD_BE_NULL: '必須Fieldの値が空になるため実行できません。',
  DUPLICATE_COLLECTION_NAME: '同じ名前のCollectionがすでにあります。',
  DUPLICATE_FIELD_NAME: '同じ名前のFieldがすでにあります。',
  DUPLICATE_OPTION_NAME: '同じ名前の選択肢がすでにあります。',
  COLLECTION_NOT_FOUND: 'Collectionが見つかりません。ほかの画面で削除された可能性があります。',
  FIELD_NOT_FOUND: 'Fieldが見つかりません。ほかの画面で削除された可能性があります。',
  RECORD_NOT_FOUND: 'Recordが見つかりません。ほかの画面で削除された可能性があります。',
  OPTION_NOT_FOUND: '選択肢が見つかりません。ほかの画面で削除された可能性があります。',
  NOT_FOUND: '対象が見つかりません。',
  DATABASE_ERROR: 'サーバー内部でエラーが発生しました。ログを確認してください。',
};

export function errorText(error: unknown): string {
  if (error instanceof ApiError) return `${ERROR_TEXT[error.code] ?? 'エラーが発生しました。'}（${error.code}）`;
  return error instanceof Error ? error.message : String(error);
}
