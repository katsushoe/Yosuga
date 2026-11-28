import { useState } from 'react';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import IconButton from '@mui/material/IconButton';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import Add from '@mui/icons-material/Add';
import Close from '@mui/icons-material/Close';
import type { Field, Filter, FilterOp } from './api';
import { fromDraft, OPERATOR_LABEL, OPERATORS, toDraft, type Draft } from './values';
import { ValueEditor } from './ValueEditor';

interface Row { key: number; field_id: string; op: FilterOp; draft: Draft; nullValue: boolean }

let nextKey = 1;

/** contains/not_contains on MultiSelect take a single option ID; eq/ne take an ID set. */
const singleChoice = (field: Field, op: FilterOp) =>
  field.data_type === 'MultiSelect' && (op === 'contains' || op === 'not_contains');

function rowFromFilter(fields: Field[], filter: Filter): Row | null {
  const field = fields.find(f => f.id === filter.field_id);
  if (!field) return null;
  const draft = singleChoice(field, filter.op) && typeof filter.value === 'string'
    ? filter.value : toDraft(field.data_type, filter.value);
  return { key: nextKey++, field_id: field.id, op: filter.op, draft, nullValue: filter.value === null };
}

/** Converts a row to an API filter, or null while it is incomplete or invalid. */
function toFilter(fields: Field[], row: Row): Filter | null {
  const field = fields.find(f => f.id === row.field_id);
  if (!field) return null;
  if (row.nullValue) return row.op === 'eq' || row.op === 'ne' ? { field_id: field.id, op: row.op, value: null } : null;
  if (singleChoice(field, row.op))
    return typeof row.draft === 'string' && row.draft !== '' ? { field_id: field.id, op: row.op, value: row.draft } : null;
  const parsed = fromDraft(field.data_type, row.draft);
  if (!parsed.ok || parsed.value === null) return null;
  return { field_id: field.id, op: row.op, value: parsed.value };
}

/**
 * AND filters. Incomplete rows stay in the panel and are not applied or saved; only complete filters
 * are passed to `onApply`.
 */
export function FilterPanel({ fields, filters, onApply }: {
  fields: Field[]; filters: Filter[]; onApply: (filters: Filter[]) => void;
}) {
  const [rows, setRows] = useState<Row[]>(() =>
    filters.map(f => rowFromFilter(fields, f)).filter((r): r is Row => r !== null));

  const update = (next: Row[]) => {
    setRows(next);
    onApply(next.map(r => toFilter(fields, r)).filter((f): f is Filter => f !== null));
  };
  const change = (key: number, patch: Partial<Row>) => update(rows.map(r => (r.key === key ? { ...r, ...patch } : r)));

  return (
    <Box sx={{ px: 2, pb: 1.5 }}>
      {rows.map(row => {
        const field = fields.find(f => f.id === row.field_id);
        if (!field) return null; // deleted Field: the server already removed its filters
        const complete = toFilter(fields, row) !== null;
        return (
          <Stack key={row.key} direction="row" spacing={1} sx={{ alignItems: 'center', mb: 1, flexWrap: 'wrap', rowGap: 1 }}>
            <TextField select label="Field" value={row.field_id} sx={{ minWidth: 160 }}
              onChange={e => {
                const f = fields.find(x => x.id === e.target.value)!;
                change(row.key, { field_id: f.id, op: OPERATORS[f.data_type][0], draft: toDraft(f.data_type, null), nullValue: false });
              }}>
              {fields.map(f => <MenuItem key={f.id} value={f.id}>{f.name}</MenuItem>)}
            </TextField>
            <TextField select label="条件" value={row.op} sx={{ minWidth: 110 }}
              onChange={e => {
                const op = e.target.value as FilterOp;
                const reset = singleChoice(field, op) !== singleChoice(field, row.op);
                change(row.key, { op, ...(reset ? { draft: singleChoice(field, op) ? '' : [] } : {}),
                  nullValue: row.nullValue && (op === 'eq' || op === 'ne') });
              }}>
              {OPERATORS[field.data_type].map(op => <MenuItem key={op} value={op}>{OPERATOR_LABEL[op]}</MenuItem>)}
            </TextField>
            {(row.op === 'eq' || row.op === 'ne') && (
              <TextField select label="対象" value={row.nullValue ? 'null' : 'value'} sx={{ minWidth: 110 }}
                onChange={e => change(row.key, { nullValue: e.target.value === 'null' })}>
                <MenuItem value="value">値</MenuItem>
                <MenuItem value="null">{row.op === 'eq' ? '空（値なし）' : '値あり'}</MenuItem>
              </TextField>
            )}
            {!row.nullValue && (
              <ValueEditor type={field.data_type} options={field.options} draft={row.draft} label="値"
                single={singleChoice(field, row.op)} allowEmpty={false}
                onChange={draft => change(row.key, { draft })} />
            )}
            {!complete && <Typography variant="caption" color="warning.main">未適用（値を入力してください）</Typography>}
            <IconButton aria-label="この条件を削除" onClick={() => update(rows.filter(r => r.key !== row.key))}>
              <Close fontSize="small" />
            </IconButton>
          </Stack>
        );
      })}
      <Stack direction="row" spacing={1}>
        <Button startIcon={<Add />} disabled={fields.length === 0} onClick={() => {
          const f = fields[0];
          update([...rows, { key: nextKey++, field_id: f.id, op: OPERATORS[f.data_type][0], draft: toDraft(f.data_type, null), nullValue: false }]);
        }}>条件を追加</Button>
        {rows.length > 0 && <Button onClick={() => update([])}>すべて解除</Button>}
      </Stack>
    </Box>
  );
}
