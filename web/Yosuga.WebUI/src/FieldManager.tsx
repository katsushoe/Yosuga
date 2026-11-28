import { useState } from 'react';
import { Controller, useFieldArray, useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Divider from '@mui/material/Divider';
import Drawer from '@mui/material/Drawer';
import FormControlLabel from '@mui/material/FormControlLabel';
import IconButton from '@mui/material/IconButton';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemText from '@mui/material/ListItemText';
import MenuItem from '@mui/material/MenuItem';
import Stack from '@mui/material/Stack';
import Switch from '@mui/material/Switch';
import TextField from '@mui/material/TextField';
import Tooltip from '@mui/material/Tooltip';
import Typography from '@mui/material/Typography';
import Add from '@mui/icons-material/Add';
import Close from '@mui/icons-material/Close';
import DeleteOutline from '@mui/icons-material/DeleteOutlineOutlined';
import DragIndicator from '@mui/icons-material/DragIndicator';
import EditOutlined from '@mui/icons-material/EditOutlined';
import Check from '@mui/icons-material/Check';
import { DATA_TYPES, api, errorText, type DataType, type Field, type Option } from './api';
import { ConfirmDialog, MoveButtons, move, useDragReorder } from './common';
import { fromDraft, toDraft, TYPE_LABEL, type Draft } from './values';
import { ValueEditor } from './ValueEditor';

const isSelect = (t: DataType) => t === 'SingleSelect' || t === 'MultiSelect';

export function FieldManager({ open, collectionId, fields, onClose, onChanged }: {
  open: boolean; collectionId: string; fields: Field[]; onClose: () => void; onChanged: () => Promise<unknown>;
}) {
  const [editing, setEditing] = useState<Field | 'new' | null>(null);
  const [deleting, setDeleting] = useState<Field | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);

  const reorder = async (from: number, to: number) => {
    setBusy(true);
    setError(null);
    try {
      await api.reorderFields(collectionId, move(fields, from, to).map(f => f.id));
    } catch (e) {
      setError(e);
    } finally {
      await onChanged();
      setBusy(false);
    }
  };
  const drag = useDragReorder((from, to) => { void reorder(from, to); });

  return (
    <Drawer anchor="right" open={open} onClose={onClose} slotProps={{ paper: { sx: { width: 420, maxWidth: '100%' } } }}>
      <Stack direction="row" sx={{ alignItems: 'center', px: 2, py: 1.5 }}>
        <Typography variant="h6" component="h2" sx={{ flexGrow: 1 }}>Field管理</Typography>
        <IconButton aria-label="閉じる" onClick={onClose}><Close /></IconButton>
      </Stack>
      <Divider />
      <Box sx={{ p: 2 }}>
        <Button variant="contained" startIcon={<Add />} onClick={() => setEditing('new')}>Fieldを追加</Button>
        <Typography variant="body2" color="text.secondary" sx={{ mt: 1 }}>
          ドラッグまたは矢印ボタンで並び順を変更します。データ型は作成後に変更できません。
        </Typography>
        {error !== null && <Alert severity="error" sx={{ mt: 1 }} onClose={() => setError(null)}>{errorText(error)}</Alert>}
      </Box>
      <List dense>
        {fields.map((field, index) => (
          <ListItem key={field.id} {...drag.props(index)} className={drag.overIndex === index ? 'drag-over' : undefined}
            secondaryAction={
              <Stack direction="row">
                <MoveButtons index={index} count={fields.length} onMove={(a, b) => { void reorder(a, b); }} label="Field" disabled={busy} />
                <Tooltip title="編集">
                  <IconButton size="small" aria-label={`${field.name}を編集`} onClick={() => setEditing(field)}>
                    <EditOutlined fontSize="inherit" />
                  </IconButton>
                </Tooltip>
                <Tooltip title="削除">
                  <IconButton size="small" aria-label={`${field.name}を削除`} onClick={() => setDeleting(field)}>
                    <DeleteOutline fontSize="inherit" />
                  </IconButton>
                </Tooltip>
              </Stack>
            }>
            <DragIndicator fontSize="small" sx={{ color: 'text.disabled', mr: 1, cursor: 'grab' }} />
            <ListItemText sx={{ pr: 15 }}
              primary={<>{field.name}{field.required && <Chip label="必須" size="small" sx={{ ml: 1 }} />}</>}
              secondary={TYPE_LABEL[field.data_type] + (field.description ? ` ・ ${field.description}` : '')}
              slotProps={{ secondary: { noWrap: true } }} />
          </ListItem>
        ))}
      </List>
      {fields.length === 0 && <Typography color="text.secondary" sx={{ px: 2 }}>Fieldがありません。</Typography>}
      {editing !== null && (
        <FieldDialog collectionId={collectionId} field={editing === 'new' ? null : editing}
          onClose={() => setEditing(null)} onChanged={onChanged} />
      )}
      <ConfirmDialog open={deleting !== null} title="Fieldの削除" onClose={() => setDeleting(null)}
        onConfirm={async () => { await api.deleteField(collectionId, deleting!.id); await onChanged(); }}>
        <Typography>
          Field「{deleting?.name}」と全Recordのこの列の値を削除します。この操作は元に戻せません。
        </Typography>
      </ConfirmDialog>
    </Drawer>
  );
}

const fieldSchema = z.object({
  name: z.string().trim().min(1, '名前を入力してください。'),
  description: z.string(),
  data_type: z.enum(DATA_TYPES as [DataType, ...DataType[]]),
  required: z.boolean(),
  option_names: z.array(z.object({ name: z.string() })),
});
type FieldForm = z.infer<typeof fieldSchema>;

function FieldDialog({ collectionId, field, onClose, onChanged }: {
  collectionId: string; field: Field | null; onClose: () => void; onChanged: () => Promise<unknown>;
}) {
  const [error, setError] = useState<unknown>(null);
  const [current, setCurrent] = useState<Field | null>(field);
  const [defaultDraft, setDefaultDraft] = useState<Draft>(
    toDraft(field?.data_type ?? 'Text', field?.default_value ?? null));
  const [defaultError, setDefaultError] = useState<string | null>(null);
  const { control, register, handleSubmit, watch, formState } = useForm<FieldForm>({
    resolver: zodResolver(fieldSchema),
    defaultValues: {
      name: field?.name ?? '', description: field?.description ?? '', data_type: field?.data_type ?? 'Text',
      required: field?.required ?? false, option_names: [],
    },
  });
  const optionNames = useFieldArray({ control, name: 'option_names' });
  const type = watch('data_type');

  const submit = handleSubmit(async form => {
    setError(null);
    setDefaultError(null);
    const parsed = fromDraft(type, defaultDraft);
    if (!parsed.ok) {
      setDefaultError(parsed.message);
      return;
    }
    try {
      if (current) {
        await api.updateField(collectionId, current.id, {
          name: form.name, description: form.description, required: form.required, default_value: parsed.value,
        });
      } else {
        const names = form.option_names.map(o => o.name.trim()).filter(Boolean);
        const created = await api.createField(collectionId, {
          name: form.name, description: form.description, data_type: form.data_type,
          ...(isSelect(form.data_type) ? { option_names: names } : {}),
        });
        // Option IDs exist only after creation, so the default value and required flag are set afterwards.
        if (parsed.value !== null || form.required) {
          try {
            await api.updateField(collectionId, created.id, { default_value: parsed.value, required: form.required });
          } catch (e) {
            setCurrent(created);
            await onChanged();
            throw e;
          }
        }
      }
      await onChanged();
      onClose();
    } catch (e) {
      setError(e);
    }
  });

  // For a new select field the default refers to options that do not exist yet.
  const defaultOptions: Option[] = current?.options ?? [];
  const canSetDefault = !isSelect(type) || current !== null;

  return (
    <Dialog open onClose={() => !formState.isSubmitting && onClose()} maxWidth="sm" fullWidth>
      <form onSubmit={submit} noValidate>
        <DialogTitle>{field ? 'Fieldの編集' : 'Fieldの追加'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField label="名前" required autoFocus {...register('name')}
              error={!!formState.errors.name} helperText={formState.errors.name?.message} />
            <TextField label="説明" multiline minRows={2} {...register('description')} />
            <Controller control={control} name="data_type" render={({ field: f }) => (
              <TextField select label="データ型" value={f.value} disabled={current !== null}
                helperText={current ? 'データ型は変更できません。' : undefined}
                onChange={e => { f.onChange(e.target.value); setDefaultDraft(toDraft(e.target.value as DataType, null)); }}>
                {DATA_TYPES.map(t => <MenuItem key={t} value={t}>{TYPE_LABEL[t]}（{t}）</MenuItem>)}
              </TextField>
            )} />
            <Controller control={control} name="required" render={({ field: f }) => (
              <FormControlLabel label="必須" control={<Switch checked={f.value} onChange={e => f.onChange(e.target.checked)} />} />
            )} />
            {isSelect(type) && current === null && (
              <Box>
                <Typography variant="subtitle2">選択肢</Typography>
                {optionNames.fields.map((o, i) => (
                  <Stack key={o.id} direction="row" spacing={1} sx={{ mt: 1 }}>
                    <TextField fullWidth label={`選択肢${i + 1}`} {...register(`option_names.${i}.name`)} />
                    <IconButton aria-label={`選択肢${i + 1}を削除`} onClick={() => optionNames.remove(i)}><DeleteOutline /></IconButton>
                  </Stack>
                ))}
                <Button startIcon={<Add />} sx={{ mt: 1 }} onClick={() => optionNames.append({ name: '' })}>選択肢を追加</Button>
              </Box>
            )}
            {isSelect(type) && current !== null && (
              <OptionEditor collectionId={collectionId} field={current}
                onChanged={async () => {
                  await onChanged();
                  const fresh = (await api.listFields(collectionId)).find(f => f.id === current.id);
                  if (fresh) setCurrent(fresh);
                }} />
            )}
            {canSetDefault ? (
              <Box>
                <Typography variant="subtitle2" sx={{ mb: 1 }}>初期値（Record作成時に省略した場合の値）</Typography>
                <ValueEditor type={type} options={defaultOptions} draft={defaultDraft} onChange={setDefaultDraft}
                  label="初期値" fullWidth />
                {defaultError && <Typography color="error" variant="caption">{defaultError}</Typography>}
              </Box>
            ) : (
              <Typography variant="body2" color="text.secondary">
                選択型の初期値は、Fieldを作成した後に編集画面で設定できます。
              </Typography>
            )}
            {error !== null && <Alert severity="error">{errorText(error)}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose} disabled={formState.isSubmitting}>{current && !field ? '閉じる' : 'キャンセル'}</Button>
          <Button type="submit" variant="contained" disabled={formState.isSubmitting}>保存</Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

function OptionEditor({ collectionId, field, onChanged }: {
  collectionId: string; field: Field; onChanged: () => Promise<unknown>;
}) {
  const [error, setError] = useState<unknown>(null);
  const [busy, setBusy] = useState(false);
  const [newName, setNewName] = useState('');
  const [renaming, setRenaming] = useState<{ id: string; name: string } | null>(null);
  const [deleting, setDeleting] = useState<Option | null>(null);
  const options = field.options;

  const run = async (action: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await action();
      return true;
    } catch (e) {
      setError(e);
      return false;
    } finally {
      await onChanged();
      setBusy(false);
    }
  };
  const reorder = (from: number, to: number) =>
    void run(() => api.reorderOptions(collectionId, field.id, move(options, from, to).map(o => o.id)));
  const drag = useDragReorder(reorder);

  return (
    <Box>
      <Typography variant="subtitle2">選択肢</Typography>
      <List dense disablePadding>
        {options.map((option, index) => (
          <ListItem key={option.id} disableGutters {...drag.props(index)}
            className={drag.overIndex === index ? 'drag-over' : undefined}>
            <DragIndicator fontSize="small" sx={{ color: 'text.disabled', mr: 1, cursor: 'grab' }} />
            {renaming?.id === option.id ? (
              <TextField value={renaming.name} autoFocus fullWidth label="選択肢名"
                onChange={e => setRenaming({ id: option.id, name: e.target.value })}
                onKeyDown={async e => {
                  if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); setRenaming(null); }
                  if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
                    e.preventDefault();
                    if (await run(() => api.updateOption(collectionId, field.id, option.id, renaming.name.trim()))) setRenaming(null);
                  }
                }} />
            ) : (
              <ListItemText primary={option.name} />
            )}
            {renaming?.id === option.id ? (
              <IconButton size="small" aria-label="名前を確定" disabled={busy}
                onClick={async () => {
                  if (await run(() => api.updateOption(collectionId, field.id, option.id, renaming.name.trim()))) setRenaming(null);
                }}><Check fontSize="inherit" /></IconButton>
            ) : (
              <IconButton size="small" aria-label={`${option.name}の名前を変更`} onClick={() => setRenaming({ id: option.id, name: option.name })}>
                <EditOutlined fontSize="inherit" />
              </IconButton>
            )}
            <MoveButtons index={index} count={options.length} onMove={reorder} label="選択肢" disabled={busy} />
            <IconButton size="small" aria-label={`${option.name}を削除`} onClick={() => setDeleting(option)}>
              <DeleteOutline fontSize="inherit" />
            </IconButton>
          </ListItem>
        ))}
      </List>
      <Stack direction="row" spacing={1} sx={{ mt: 1 }}>
        <TextField label="新しい選択肢" value={newName} fullWidth onChange={e => setNewName(e.target.value)}
          onKeyDown={async e => {
            if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
              e.preventDefault();
              if (newName.trim() && await run(() => api.createOption(collectionId, field.id, newName.trim()))) setNewName('');
            }
          }} />
        <Button disabled={busy || !newName.trim()} onClick={async () => {
          if (await run(() => api.createOption(collectionId, field.id, newName.trim()))) setNewName('');
        }}>追加</Button>
      </Stack>
      {error !== null && <Alert severity="error" sx={{ mt: 1 }} onClose={() => setError(null)}>{errorText(error)}</Alert>}
      <ConfirmDialog open={deleting !== null} title="選択肢の削除" onClose={() => setDeleting(null)}
        onConfirm={async () => { await api.deleteOption(collectionId, field.id, deleting!.id); await onChanged(); }}>
        <Typography>
          選択肢「{deleting?.name}」を削除します。この選択肢を使っている値と初期値からも取り除かれます。
        </Typography>
      </ConfirmDialog>
    </Box>
  );
}
