import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  flexRender, getCoreRowModel, useReactTable, type ColumnDef, type ColumnSizingState,
} from '@tanstack/react-table';
import Alert from '@mui/material/Alert';
import Badge from '@mui/material/Badge';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import CircularProgress from '@mui/material/CircularProgress';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Divider from '@mui/material/Divider';
import IconButton from '@mui/material/IconButton';
import InputAdornment from '@mui/material/InputAdornment';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import MenuItem from '@mui/material/MenuItem';
import Popover from '@mui/material/Popover';
import Snackbar from '@mui/material/Snackbar';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Tooltip from '@mui/material/Tooltip';
import Typography from '@mui/material/Typography';
import Add from '@mui/icons-material/Add';
import ArrowDownward from '@mui/icons-material/ArrowDownward';
import ArrowUpward from '@mui/icons-material/ArrowUpward';
import ChevronLeft from '@mui/icons-material/ChevronLeft';
import ChevronRight from '@mui/icons-material/ChevronRight';
import DeleteOutline from '@mui/icons-material/DeleteOutlineOutlined';
import FilterList from '@mui/icons-material/FilterList';
import Search from '@mui/icons-material/Search';
import Tune from '@mui/icons-material/Tune';
import ViewColumn from '@mui/icons-material/ViewColumn';
import {
  PAGE_SIZES, api, errorText, type Collection, type Field, type Filter, type PageSize, type RecordItem,
  type Sort, type Value, type Values, type View, type ViewColumn as Column,
} from './api';
import { ConfirmDialog, MoveButtons, move, useDragReorder } from './common';
import { EditableCell } from './EditableCell';
import { FieldManager } from './FieldManager';
import { FilterPanel } from './FilterPanel';
import { displayValue, formatTimestamp, fromDraft, toDraft, type Draft } from './values';
import { ValueEditor } from './ValueEditor';

const MANAGED = ['created_at', 'updated_at'] as const;
const MANAGED_LABEL: Record<string, string> = { created_at: '作成日時', updated_at: '更新日時' };
const DEFAULT_WIDTH = 180;
const ACTIONS_WIDTH = 52;

/** Saved columns first (dropping deleted Fields), then unlisted Fields in declaration order. */
export function mergeColumns(saved: Column[], fields: Field[]): Column[] {
  const known = new Set<string>([...fields.map(f => f.id), ...MANAGED]);
  const result = saved.filter(c => known.has(c.key));
  const present = new Set(result.map(c => c.key));
  for (const f of fields) if (!present.has(f.id)) result.push({ key: f.id, width: DEFAULT_WIDTH, visible: true });
  for (const k of MANAGED) if (!present.has(k)) result.push({ key: k, width: DEFAULT_WIDTH, visible: false });
  return result;
}

const sameJson = (a: unknown, b: unknown) => JSON.stringify(a) === JSON.stringify(b);

export function CollectionView({ collection }: { collection: Collection }) {
  const cid = collection.id;
  const client = useQueryClient();
  const fieldsQuery = useQuery({ queryKey: ['fields', cid], queryFn: () => api.listFields(cid) });
  const viewQuery = useQuery({ queryKey: ['view', cid], queryFn: () => api.getView(cid), staleTime: Infinity });

  if (fieldsQuery.isError || viewQuery.isError) {
    return (
      <Alert severity="error" sx={{ m: 2 }} action={
        <Button color="inherit" onClick={() => { void fieldsQuery.refetch(); void viewQuery.refetch(); }}>再試行</Button>}>
        {errorText(fieldsQuery.error ?? viewQuery.error)}
      </Alert>
    );
  }
  if (!fieldsQuery.data || !viewQuery.data) return <Box sx={{ p: 3 }}><CircularProgress size={24} /></Box>;
  return (
    <Table collection={collection} fields={fieldsQuery.data} savedView={viewQuery.data}
      reloadFields={() => Promise.all([
        client.invalidateQueries({ queryKey: ['fields', cid] }),
        client.invalidateQueries({ queryKey: ['records', cid] }),
        // Deleting a Field also removes it from the saved view on the server.
        client.invalidateQueries({ queryKey: ['view', cid] }),
      ])} />
  );
}

function Table({ collection, fields, savedView, reloadFields }: {
  collection: Collection; fields: Field[]; savedView: View; reloadFields: () => Promise<unknown>;
}) {
  const cid = collection.id;
  const client = useQueryClient();
  const [view, setView] = useState<View>(savedView);
  const [offset, setOffset] = useState(0);
  const [keywordText, setKeywordText] = useState(savedView.keyword);
  const [showFilters, setShowFilters] = useState(savedView.filters.length > 0);
  const [fieldManager, setFieldManager] = useState(false);
  const [columnsAnchor, setColumnsAnchor] = useState<HTMLElement | null>(null);
  const [deleting, setDeleting] = useState<RecordItem | null>(null);
  const [adding, setAdding] = useState(false);
  const [creating, setCreating] = useState(false);
  const [message, setMessage] = useState<{ text: string; error?: boolean } | null>(null);

  // Adopt server-side view changes (e.g. after a Field deletion) without discarding local edits in flight.
  const lastSaved = useRef<View>(savedView);
  useEffect(() => {
    if (!sameJson(savedView, lastSaved.current)) {
      lastSaved.current = savedView;
      setView(savedView);
    }
  }, [savedView]);

  const columns = useMemo(() => mergeColumns(view.columns, fields), [view.columns, fields]);
  const fieldById = useMemo(() => new Map(fields.map(f => [f.id, f])), [fields]);

  // Persist the view (debounced). The last save wins, as specified for concurrent browsers.
  const saveTimer = useRef<number | undefined>(undefined);
  const persist = useCallback((next: View) => {
    window.clearTimeout(saveTimer.current);
    saveTimer.current = window.setTimeout(async () => {
      try {
        const stored = await api.setView(cid, next);
        lastSaved.current = stored;
        client.setQueryData(['view', cid], stored);
      } catch (e) {
        setMessage({ text: `表示設定を保存できませんでした：${errorText(e)}`, error: true });
      }
    }, 400);
  }, [cid, client]);
  useEffect(() => () => window.clearTimeout(saveTimer.current), []);

  const updateView = (patch: Partial<View>, resetPage: boolean) => {
    const next = { ...view, ...patch };
    if (patch.columns === undefined) next.columns = columns; // keep merged widths/order stable
    if (sameJson(next, view)) return;
    setView(next);
    persist(next);
    if (resetPage) setOffset(0);
  };

  // Keyword: applied after typing pauses; returns to the first page.
  useEffect(() => {
    const t = window.setTimeout(() => {
      if (keywordText !== view.keyword) updateView({ keyword: keywordText }, true);
    }, 300);
    return () => window.clearTimeout(t);
  });

  const filterTimer = useRef<number | undefined>(undefined);
  const applyFilters = (filters: Filter[]) => {
    window.clearTimeout(filterTimer.current);
    filterTimer.current = window.setTimeout(() => updateView({ filters }, true), 300);
  };

  const recordsKey = ['records', cid, { offset, limit: view.page_size, sort: view.sort, keyword: view.keyword, filters: view.filters }];
  const records = useQuery({
    queryKey: recordsKey,
    queryFn: () => api.queryRecords(cid, { offset, limit: view.page_size, sort: view.sort, keyword: view.keyword, filters: view.filters }),
    placeholderData: keepPreviousData,
  });
  const items = records.data?.items ?? [];

  useEffect(() => {
    // A deletion can empty the last page; step back instead of showing an empty table.
    if (records.data && records.data.items.length === 0 && offset > 0 && !records.isPlaceholderData)
      setOffset(Math.max(0, offset - view.page_size));
  }, [records.data, records.isPlaceholderData, offset, view.page_size]);

  const saveCell = async (record: RecordItem, fieldId: string, value: Value) => {
    const updated = await api.updateRecord(cid, record.id, { [fieldId]: value });
    client.setQueryData(recordsKey, (page: typeof records.data) =>
      page ? { ...page, items: page.items.map(r => (r.id === updated.id ? updated : r)) } : page);
  };

  const toggleSort = (key: string) => {
    const current = view.sort;
    const sort: Sort | null = current?.key !== key ? { key, direction: 'asc' }
      : current.direction === 'asc' ? { key, direction: 'desc' } : null;
    updateView({ sort }, true);
  };

  // ---- TanStack Table column model -------------------------------------------------------------
  const visible = columns.filter(c => c.visible);
  const [sizing, setSizing] = useState<ColumnSizingState>({});
  // Rebuilt each render: the cell renderers close over the current page key for cache updates.
  const columnDefs: ColumnDef<RecordItem>[] = [
    ...visible.map((col): ColumnDef<RecordItem> => {
      const field = fieldById.get(col.key);
      return {
        id: col.key,
        size: col.width,
        minSize: 64,
        maxSize: 1024,
        header: field ? field.name : MANAGED_LABEL[col.key],
        cell: ({ row }) => field
          ? <EditableCell field={field} value={row.original.values[field.id] ?? null}
              onSave={value => saveCell(row.original, field.id, value)} />
          : <Box className="yosuga-cell readonly">
              {formatTimestamp(col.key === 'created_at' ? row.original.created_at : row.original.updated_at)}
            </Box>,
      };
    }),
    {
      id: '__actions', size: ACTIONS_WIDTH, enableResizing: false, header: '',
      cell: ({ row }) => (
        <Tooltip title="このRecordを削除">
          <IconButton size="small" aria-label={`Record ${row.original.id}を削除`} onClick={() => setDeleting(row.original)}>
            <DeleteOutline fontSize="small" />
          </IconButton>
        </Tooltip>
      ),
    },
  ];

  const table = useReactTable({
    data: items,
    columns: columnDefs,
    getRowId: r => r.id,
    getCoreRowModel: getCoreRowModel(),
    columnResizeMode: 'onChange',
    enableColumnResizing: true,
    state: { columnSizing: sizing },
    onColumnSizingChange: setSizing,
  });

  // Save widths once a resize gesture ends.
  const resizing = table.getState().columnSizingInfo.isResizingColumn;
  useEffect(() => {
    if (resizing || Object.keys(sizing).length === 0) return;
    const next = columns.map(c => (sizing[c.key] ? { ...c, width: Math.round(Math.min(1024, Math.max(64, sizing[c.key]))) } : c));
    setSizing({});
    updateView({ columns: next }, false);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [resizing]);

  const moveColumn = (fromKey: string, toKey: string) => {
    const from = columns.findIndex(c => c.key === fromKey);
    const to = columns.findIndex(c => c.key === toKey);
    updateView({ columns: move(columns, from, to) }, false);
  };
  const headerDrag = useDragReorder((from, to) => moveColumn(visible[from].key, visible[to].key));

  // ---- Record creation -------------------------------------------------------------------------
  const needsInput = fields.some(f => f.required && f.default_value === null);
  const addRecord = async () => {
    if (needsInput) {
      setAdding(true);
      return;
    }
    setCreating(true);
    try {
      await api.createRecord(cid, {});
      await client.invalidateQueries({ queryKey: ['records', cid] });
      setMessage({ text: 'Recordを追加しました。' });
    } catch (e) {
      setMessage({ text: `Recordを追加できませんでした：${errorText(e)}`, error: true });
    } finally {
      setCreating(false);
    }
  };

  const activeFilters = view.filters.length;
  const sortLabel = (key: string) => (view.sort?.key === key ? view.sort.direction : null);
  const effectiveSort = view.sort ?? collection.default_sort;

  return (
    <Box sx={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
      <Box sx={{ px: 2, pt: 1.5, pb: 1 }}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap', rowGap: 1 }}>
          <Typography variant="h6" component="h2" noWrap sx={{ mr: 1, maxWidth: 320 }}>{collection.name}</Typography>
          <TextField placeholder="全Fieldをキーワード検索" value={keywordText} onChange={e => setKeywordText(e.target.value)}
            sx={{ width: 260 }} slotProps={{
              htmlInput: { 'aria-label': 'キーワード検索' },
              input: { startAdornment: <InputAdornment position="start"><Search fontSize="small" /></InputAdornment> },
            }} />
          <Badge badgeContent={activeFilters} color="primary">
            <Button variant={showFilters ? 'contained' : 'outlined'} startIcon={<FilterList />}
              onClick={() => setShowFilters(s => !s)} aria-expanded={showFilters}>フィルター</Button>
          </Badge>
          <Button variant="outlined" startIcon={<ViewColumn />} onClick={e => setColumnsAnchor(e.currentTarget)}>列の表示</Button>
          <Button variant="outlined" startIcon={<Tune />} onClick={() => setFieldManager(true)}>Field管理</Button>
          {records.isFetching && <CircularProgress size={18} aria-label="読み込み中" />}
        </Stack>
        {collection.description && (
          <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>{collection.description}</Typography>
        )}
      </Box>
      {showFilters && <FilterPanel key={fields.map(f => f.id).join()} fields={fields} filters={view.filters} onApply={applyFilters} />}
      <Divider />
      {records.isError && (
        <Alert severity="error" sx={{ m: 1 }} action={<Button color="inherit" onClick={() => records.refetch()}>再試行</Button>}>
          {errorText(records.error)}
        </Alert>
      )}
      <Box sx={{ flexGrow: 1, overflow: 'auto', minHeight: 0 }}>
        {fields.length === 0 ? (
          <Box sx={{ p: 3 }}>
            <Typography color="text.secondary" sx={{ mb: 1 }}>Fieldがありません。まず列となるFieldを追加してください。</Typography>
            <Button variant="contained" startIcon={<Add />} onClick={() => setFieldManager(true)}>Fieldを追加</Button>
          </Box>
        ) : (
          <table className="yosuga-table" style={{ width: table.getTotalSize() }}>
            <thead>
              {table.getHeaderGroups().map(group => (
                <tr key={group.id}>
                  {group.headers.map((header, index) => {
                    const key = header.column.id;
                    const isAction = key === '__actions';
                    const dir = sortLabel(key);
                    return (
                      <th key={header.id} style={{ width: header.getSize() }} scope="col"
                        aria-sort={dir === 'asc' ? 'ascending' : dir === 'desc' ? 'descending' : 'none'}
                        {...(isAction ? {} : headerDrag.props(index))}
                        className={headerDrag.overIndex === index ? 'drop-target' : undefined}>
                        {!isAction && (
                          <Box component="button" type="button" onClick={() => toggleSort(key)}
                            title="クリックで昇順・降順・解除を切り替え。ドラッグで列を移動"
                            sx={{
                              all: 'unset', boxSizing: 'border-box', display: 'flex', alignItems: 'center', gap: 0.5,
                              width: '100%', px: 1, py: 0.75, cursor: 'pointer',
                              '&:focus-visible': { outline: '2px solid var(--yosuga-accent)', outlineOffset: -2 },
                            }}>
                            <Box component="span" sx={{ overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }}>
                              {flexRender(header.column.columnDef.header, header.getContext())}
                              {fieldById.get(key)?.required && <Box component="span" sx={{ color: 'error.main' }}> *</Box>}
                            </Box>
                            {dir === 'asc' && <ArrowUpward sx={{ fontSize: 14 }} />}
                            {dir === 'desc' && <ArrowDownward sx={{ fontSize: 14 }} />}
                          </Box>
                        )}
                        {header.column.getCanResize() && (
                          <div className={`yosuga-resizer${header.column.getIsResizing() ? ' active' : ''}`}
                            role="separator" aria-orientation="vertical" aria-label={`${String(header.column.columnDef.header)}の列幅`}
                            draggable={false} onDragStart={e => { e.preventDefault(); e.stopPropagation(); }}
                            onMouseDown={header.getResizeHandler()} onTouchStart={header.getResizeHandler()}
                            onDoubleClick={() => updateView({ columns: columns.map(c => (c.key === key ? { ...c, width: DEFAULT_WIDTH } : c)) }, false)} />
                        )}
                      </th>
                    );
                  })}
                </tr>
              ))}
            </thead>
            <tbody>
              {table.getRowModel().rows.map(row => (
                <tr key={row.id}>
                  {row.getVisibleCells().map(cell => (
                    <td key={cell.id} style={{ width: cell.column.getSize() }}>
                      {flexRender(cell.column.columnDef.cell, cell.getContext())}
                    </td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {fields.length > 0 && records.isSuccess && items.length === 0 && (
          <Typography color="text.secondary" sx={{ p: 2 }}>
            {view.keyword.trim() || view.filters.length ? '条件に一致するRecordはありません。' : 'Recordがありません。'}
          </Typography>
        )}
      </Box>
      <Divider />
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center', px: 2, py: 1, flexWrap: 'wrap', rowGap: 1 }}>
        <Button variant="contained" startIcon={<Add />} disabled={fields.length === 0 || creating} onClick={addRecord}>
          Recordを追加
        </Button>
        <Box sx={{ flexGrow: 1 }} />
        <Typography variant="body2" color="text.secondary">
          並び順：{effectiveSort.key in MANAGED_LABEL ? MANAGED_LABEL[effectiveSort.key] : fieldById.get(effectiveSort.key)?.name ?? '—'}
          {effectiveSort.direction === 'asc' ? '（昇順）' : '（降順）'}{view.sort ? '' : '・既定'}
        </Typography>
        <TextField select label="表示件数" value={view.page_size} sx={{ width: 110 }}
          onChange={e => updateView({ page_size: Number(e.target.value) as PageSize }, true)}>
          {PAGE_SIZES.map(n => <MenuItem key={n} value={n}>{n}件</MenuItem>)}
        </TextField>
        <Typography variant="body2" aria-live="polite">
          {items.length > 0 ? `${offset + 1}～${offset + items.length}件目` : '0件'}
        </Typography>
        <IconButton aria-label="前のページ" disabled={offset === 0 || records.isFetching}
          onClick={() => setOffset(Math.max(0, offset - view.page_size))}><ChevronLeft /></IconButton>
        <IconButton aria-label="次のページ" disabled={records.data?.next_offset == null || records.isFetching}
          onClick={() => setOffset(records.data!.next_offset!)}><ChevronRight /></IconButton>
      </Stack>

      <ColumnsPopover anchor={columnsAnchor} onClose={() => setColumnsAnchor(null)} columns={columns}
        label={key => fieldById.get(key)?.name ?? MANAGED_LABEL[key]}
        onChange={next => updateView({ columns: next }, false)} />
      <FieldManager open={fieldManager} collectionId={cid} fields={fields} onClose={() => setFieldManager(false)}
        onChanged={reloadFields} />
      <ConfirmDialog open={deleting !== null} title="Recordの削除" onClose={() => setDeleting(null)}
        onConfirm={async () => {
          await api.deleteRecord(cid, deleting!.id);
          await client.invalidateQueries({ queryKey: ['records', cid] });
        }}>
        <Typography>次のRecordを削除します。この操作は元に戻せません。</Typography>
        <Typography variant="body2" sx={{ mt: 1, fontFamily: 'monospace' }}>Record ID：{deleting?.id}</Typography>
        {deleting && fields[0] && displayValue(fields[0], deleting.values[fields[0].id] ?? null) && (
          <Typography variant="body2" sx={{ mt: 0.5 }}>
            {fields[0].name}：{displayValue(fields[0], deleting.values[fields[0].id] ?? null)}
          </Typography>
        )}
      </ConfirmDialog>
      {adding && (
        <NewRecordDialog fields={fields} onClose={() => setAdding(false)} onCreate={async values => {
          await api.createRecord(cid, values);
          await client.invalidateQueries({ queryKey: ['records', cid] });
          setMessage({ text: 'Recordを追加しました。' });
        }} />
      )}
      <Snackbar open={message !== null} autoHideDuration={message?.error ? null : 3000} onClose={() => setMessage(null)}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}>
        <Alert severity={message?.error ? 'error' : 'success'} onClose={() => setMessage(null)} variant="filled">
          {message?.text}
        </Alert>
      </Snackbar>
    </Box>
  );
}

function ColumnsPopover({ anchor, onClose, columns, label, onChange }: {
  anchor: HTMLElement | null; onClose: () => void; columns: Column[]; label: (key: string) => string;
  onChange: (columns: Column[]) => void;
}) {
  const drag = useDragReorder((from, to) => onChange(move(columns, from, to)));
  return (
    <Popover open={anchor !== null} anchorEl={anchor} onClose={onClose}
      anchorOrigin={{ vertical: 'bottom', horizontal: 'left' }}>
      <Typography variant="subtitle2" sx={{ px: 2, pt: 1.5 }}>列の表示と並び順</Typography>
      <Typography variant="caption" color="text.secondary" sx={{ px: 2, display: 'block' }}>
        列幅は見出しの右端をドラッグして調整します（ダブルクリックで既定幅）。
      </Typography>
      <List dense sx={{ minWidth: 300 }}>
        {columns.map((col, index) => (
          <ListItem key={col.key} {...drag.props(index)} className={drag.overIndex === index ? 'drag-over' : undefined}
            secondaryAction={<MoveButtons index={index} count={columns.length} label="列"
              onMove={(a, b) => onChange(move(columns, a, b))} />}>
            <Checkbox edge="start" size="small" checked={col.visible}
              slotProps={{ input: { 'aria-label': `${label(col.key)}を表示` } }}
              onChange={e => onChange(columns.map(c => (c.key === col.key ? { ...c, visible: e.target.checked } : c)))} />
            <ListItemText primary={label(col.key)} sx={{ pr: 8 }} />
          </ListItem>
        ))}
      </List>
    </Popover>
  );
}

function NewRecordDialog({ fields, onClose, onCreate }: {
  fields: Field[]; onClose: () => void; onCreate: (values: Values) => Promise<unknown>;
}) {
  const [drafts, setDrafts] = useState<Record<string, Draft>>(() =>
    Object.fromEntries(fields.map(f => [f.id, toDraft(f.data_type, f.default_value)])));
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const submit = async () => {
    const values: Values = {};
    const problems: Record<string, string> = {};
    for (const f of fields) {
      const parsed = fromDraft(f.data_type, drafts[f.id]);
      if (!parsed.ok) problems[f.id] = parsed.message;
      else if (parsed.value === null && f.required) problems[f.id] = '必須です。';
      else values[f.id] = parsed.value;
    }
    setErrors(problems);
    if (Object.keys(problems).length) return;
    setBusy(true);
    setError(null);
    try {
      await onCreate(values);
      onClose();
    } catch (e) {
      setError(e);
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open onClose={() => !busy && onClose()} maxWidth="sm" fullWidth>
      <DialogTitle>Recordの追加</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {fields.map(f => (
            <Box key={f.id}>
              <Typography variant="subtitle2">{f.name}{f.required && <Box component="span" sx={{ color: 'error.main' }}> *</Box>}</Typography>
              <ValueEditor type={f.data_type} options={f.options} draft={drafts[f.id]} fullWidth label={f.name}
                onChange={d => setDrafts(s => ({ ...s, [f.id]: d }))} />
              {errors[f.id] && <Typography variant="caption" color="error">{errors[f.id]}</Typography>}
            </Box>
          ))}
          {error !== null && <Alert severity="error">{errorText(error)}</Alert>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose} disabled={busy}>キャンセル</Button>
        <Button variant="contained" onClick={submit} disabled={busy}>追加</Button>
      </DialogActions>
    </Dialog>
  );
}
