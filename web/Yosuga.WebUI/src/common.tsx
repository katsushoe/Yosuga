import { useState, type DragEvent, type ReactNode } from 'react';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import IconButton from '@mui/material/IconButton';
import Tooltip from '@mui/material/Tooltip';
import ArrowUpward from '@mui/icons-material/ArrowUpward';
import ArrowDownward from '@mui/icons-material/ArrowDownward';
import { errorText } from './api';

export function move<T>(items: T[], from: number, to: number): T[] {
  if (from === to || from < 0 || to < 0 || from >= items.length || to >= items.length) return items;
  const next = items.slice();
  const [item] = next.splice(from, 1);
  next.splice(to, 0, item);
  return next;
}

/** HTML5 drag & drop for a vertical or horizontal list. `onMove(from, to)` is called on drop. */
export function useDragReorder(onMove: (from: number, to: number) => void) {
  const [dragIndex, setDragIndex] = useState<number | null>(null);
  const [overIndex, setOverIndex] = useState<number | null>(null);
  const props = (index: number) => ({
    draggable: true,
    onDragStart: (e: DragEvent) => {
      setDragIndex(index);
      e.dataTransfer.effectAllowed = 'move';
      e.dataTransfer.setData('text/plain', String(index));
    },
    onDragOver: (e: DragEvent) => {
      if (dragIndex === null) return;
      e.preventDefault();
      setOverIndex(index);
    },
    onDragLeave: () => setOverIndex(o => (o === index ? null : o)),
    onDrop: (e: DragEvent) => {
      e.preventDefault();
      if (dragIndex !== null && dragIndex !== index) onMove(dragIndex, index);
      setDragIndex(null);
      setOverIndex(null);
    },
    onDragEnd: () => { setDragIndex(null); setOverIndex(null); },
  });
  return { props, overIndex };
}

/** Up/down buttons: keyboard-accessible alternative to drag & drop. */
export function MoveButtons({ index, count, onMove, label, disabled }: {
  index: number; count: number; onMove: (from: number, to: number) => void; label: string; disabled?: boolean;
}) {
  return (
    <>
      <Tooltip title={`${label}を上へ`}>
        <span>
          <IconButton size="small" aria-label={`${label}を上へ移動`} disabled={disabled || index === 0}
            onClick={e => { e.stopPropagation(); onMove(index, index - 1); }}>
            <ArrowUpward fontSize="inherit" />
          </IconButton>
        </span>
      </Tooltip>
      <Tooltip title={`${label}を下へ`}>
        <span>
          <IconButton size="small" aria-label={`${label}を下へ移動`} disabled={disabled || index === count - 1}
            onClick={e => { e.stopPropagation(); onMove(index, index + 1); }}>
            <ArrowDownward fontSize="inherit" />
          </IconButton>
        </span>
      </Tooltip>
    </>
  );
}

export function ConfirmDialog({ open, title, children, confirmLabel = '削除', onConfirm, onClose }: {
  open: boolean; title: string; children: ReactNode; confirmLabel?: string;
  onConfirm: () => Promise<unknown>; onClose: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<unknown>(null);
  const close = () => { if (!busy) { setError(null); onClose(); } };
  return (
    <Dialog open={open} onClose={close} maxWidth="xs" fullWidth>
      <DialogTitle>{title}</DialogTitle>
      <DialogContent>
        {children}
        {error !== null && <Alert severity="error" sx={{ mt: 2 }}>{errorText(error)}</Alert>}
      </DialogContent>
      <DialogActions>
        <Button onClick={close} disabled={busy}>キャンセル</Button>
        <Button color="error" variant="contained" disabled={busy} onClick={async () => {
          setBusy(true);
          setError(null);
          try {
            await onConfirm();
            onClose();
          } catch (e) {
            setError(e);
          } finally {
            setBusy(false);
          }
        }}>{confirmLabel}</Button>
      </DialogActions>
    </Dialog>
  );
}
