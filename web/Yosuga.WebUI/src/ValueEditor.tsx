import type { KeyboardEvent } from 'react';
import Chip from '@mui/material/Chip';
import MenuItem from '@mui/material/MenuItem';
import Select from '@mui/material/Select';
import TextField from '@mui/material/TextField';
import Box from '@mui/material/Box';
import type { DataType, Option } from './api';
import type { Draft } from './values';

export interface EditorProps {
  type: DataType;
  options: Option[];
  draft: Draft;
  onChange: (draft: Draft) => void;
  /** Enter (or selection for single choice) */
  onCommit?: (draft: Draft) => void;
  /** Esc */
  onCancel?: () => void;
  /** Called when the editor loses focus or a select menu closes. */
  onBlur?: () => void;
  autoFocus?: boolean;
  disabled?: boolean;
  label?: string;
  fullWidth?: boolean;
  /** Forces single-choice input for MultiSelect (used by contains filters). */
  single?: boolean;
  /** Offer an explicit empty choice in selects. */
  allowEmpty?: boolean;
}

export function ValueEditor(props: EditorProps) {
  const { type, options, draft, onChange, onCommit, onCancel, onBlur, autoFocus, disabled, label, fullWidth } = props;
  const text = Array.isArray(draft) ? '' : draft;

  const keys = (e: KeyboardEvent) => {
    if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      onCancel?.();
    } else if (e.key === 'Enter' && !(type === 'LongText' && e.shiftKey) && !e.nativeEvent.isComposing) {
      e.preventDefault();
      onCommit?.(draft);
    }
  };

  if (type === 'Boolean' || type === 'SingleSelect' || (type === 'MultiSelect' && props.single)) {
    const choices = type === 'Boolean'
      ? [{ id: 'true', name: 'はい（true）' }, { id: 'false', name: 'いいえ（false）' }]
      : options;
    return (
      <Select size="small" displayEmpty value={text} disabled={disabled} autoFocus={autoFocus}
        defaultOpen={autoFocus && !!onCommit} fullWidth={fullWidth} aria-label={label} sx={{ minWidth: 120 }}
        onChange={e => { onChange(e.target.value); onCommit?.(e.target.value); }}
        onClose={() => onBlur?.()} onKeyDown={keys}>
        {(props.allowEmpty ?? true) && <MenuItem value=""><em>（空）</em></MenuItem>}
        {choices.map(o => <MenuItem key={o.id} value={o.id}>{o.name}</MenuItem>)}
      </Select>
    );
  }

  if (type === 'MultiSelect') {
    const ids = Array.isArray(draft) ? draft : [];
    return (
      <Select size="small" multiple displayEmpty value={ids} disabled={disabled} autoFocus={autoFocus}
        defaultOpen={autoFocus && !!onCommit} fullWidth={fullWidth} aria-label={label} sx={{ minWidth: 160 }}
        onChange={e => onChange(typeof e.target.value === 'string' ? e.target.value.split(',') : e.target.value)}
        onClose={() => (onCommit ? onCommit(ids) : onBlur?.())} onKeyDown={keys}
        renderValue={selected => selected.length === 0 ? <em>（空）</em> : (
          <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5 }}>
            {selected.map(id => <Chip key={id} size="small" label={options.find(o => o.id === id)?.name ?? id} />)}
          </Box>
        )}>
        {options.map(o => <MenuItem key={o.id} value={o.id}>{o.name}</MenuItem>)}
      </Select>
    );
  }

  const inputType = type === 'Date' ? 'date' : type === 'DateTime' ? 'datetime-local'
    : type === 'URL' ? 'url' : type === 'Email' ? 'email' : 'text';
  return (
    <TextField value={text} disabled={disabled} autoFocus={autoFocus} fullWidth={fullWidth} label={label}
      type={inputType} multiline={type === 'LongText'} maxRows={8}
      onChange={e => onChange(e.target.value)} onKeyDown={keys} onBlur={() => onBlur?.()}
      slotProps={{
        htmlInput: {
          'aria-label': label,
          inputMode: type === 'Integer' ? 'numeric' : type === 'Decimal' ? 'decimal' : undefined,
          step: type === 'DateTime' ? 1 : undefined,
        },
        inputLabel: inputType === 'date' || inputType === 'datetime-local' ? { shrink: true } : undefined,
      }} />
  );
}
