import { useRef, useState } from 'react';
import Box from '@mui/material/Box';
import Checkbox from '@mui/material/Checkbox';
import CircularProgress from '@mui/material/CircularProgress';
import Link from '@mui/material/Link';
import Tooltip from '@mui/material/Tooltip';
import Typography from '@mui/material/Typography';
import { errorText, type Field, type Value } from './api';
import { displayValue, fromDraft, sameValue, toDraft, type Draft } from './values';
import { ValueEditor } from './ValueEditor';

type State = 'view' | 'edit' | 'saving';

/**
 * Click to edit; Enter commits, Esc cancels. While a save is in flight further commits of the same
 * cell are ignored. A failed save keeps the draft so that the user can retry.
 */
export function EditableCell({ field, value, onSave }: {
  field: Field; value: Value; onSave: (value: Value) => Promise<unknown>;
}) {
  const [state, setState] = useState<State>('view');
  const [draft, setDraft] = useState<Draft>('');
  const [error, setError] = useState<string | null>(null);
  const busy = useRef(false);
  // Mirrors state synchronously so a blur fired while Esc unmounts the editor cannot save.
  const mode = useRef<State>('view');
  const go = (next: State) => { mode.current = next; setState(next); };

  const begin = () => {
    if (state !== 'view') return;
    setDraft(toDraft(field.data_type, value));
    go('edit');
  };

  const cancel = () => {
    if (busy.current) return;
    setError(null);
    go('view');
  };

  const commit = async (next: Draft, fromBlur = false) => {
    if (busy.current || (fromBlur && mode.current !== 'edit')) return;
    const parsed = fromDraft(field.data_type, next);
    if (!parsed.ok) {
      setError(parsed.message);
      return;
    }
    if (sameValue(parsed.value, value)) {
      setError(null);
      go('view');
      return;
    }
    busy.current = true;
    setDraft(next);
    go('saving');
    try {
      await onSave(parsed.value);
      setError(null);
      go('view');
    } catch (e) {
      setError(errorText(e));
      go('edit');
    } finally {
      busy.current = false;
    }
  };

  if (field.data_type === 'Boolean' && state === 'view' && error === null) {
    // Booleans toggle directly; the save state is shown with the same rules as other cells.
    return (
      <Box className="yosuga-cell" sx={{ py: '0 !important' }}>
        <Checkbox size="small" checked={value === true} indeterminate={value === null}
          slotProps={{ input: { 'aria-label': field.name } }}
          onChange={() => { void commit(value === true ? 'false' : 'true'); }} />
      </Box>
    );
  }

  if (state === 'view') {
    const text = displayValue(field, value);
    return (
      <Box className="yosuga-cell" tabIndex={0} role="button" aria-label={`${field.name}を編集`}
        onClick={begin} onKeyDown={e => { if (e.key === 'Enter' || e.key === 'F2') { e.preventDefault(); begin(); } }}>
        {field.data_type === 'URL' && typeof value === 'string'
          ? <Link href={value} target="_blank" rel="noopener noreferrer" onClick={e => e.stopPropagation()}>{text}</Link>
          : text || <span>&nbsp;</span>}
      </Box>
    );
  }

  return (
    <Box className={`yosuga-cell${state === 'saving' ? ' saving' : ''}${error ? ' failed' : ''}`} sx={{ p: '2px !important' }}>
      <ValueEditor type={field.data_type} options={field.options} draft={draft} onChange={setDraft}
        onCommit={d => { void commit(d); }} onCancel={cancel} onBlur={() => { void commit(draft, true); }}
        autoFocus fullWidth disabled={state === 'saving'} label={field.name} />
      {state === 'saving' && (
        <Typography variant="caption" color="text.secondary" sx={{ display: 'flex', alignItems: 'center', gap: 0.5 }}>
          <CircularProgress size={10} /> 保存中…
        </Typography>
      )}
      {error && (
        <Tooltip title="Enterで再試行、Escで編集を取り消します。">
          <Typography variant="caption" color="error" role="alert" sx={{ display: 'block' }}>
            保存失敗：{error}
          </Typography>
        </Tooltip>
      )}
    </Box>
  );
}
