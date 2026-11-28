import { useEffect, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useForm } from 'react-hook-form';
import { zodResolver } from '@hookform/resolvers/zod';
import { z } from 'zod';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogTitle from '@mui/material/DialogTitle';
import Divider from '@mui/material/Divider';
import GlobalStyles from '@mui/material/GlobalStyles';
import IconButton from '@mui/material/IconButton';
import List from '@mui/material/List';
import ListItem from '@mui/material/ListItem';
import ListItemButton from '@mui/material/ListItemButton';
import ListItemText from '@mui/material/ListItemText';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Tooltip from '@mui/material/Tooltip';
import Typography from '@mui/material/Typography';
import { alpha, useTheme } from '@mui/material/styles';
import Add from '@mui/icons-material/Add';
import DeleteOutline from '@mui/icons-material/DeleteOutlineOutlined';
import EditOutlined from '@mui/icons-material/EditOutlined';
import DragIndicator from '@mui/icons-material/DragIndicator';
import { api, errorText, type Collection } from './api';
import { ConfirmDialog, MoveButtons, move, useDragReorder } from './common';
import { CollectionView } from './CollectionView';

const COLLECTIONS = ['collections'] as const;

function selectedFromHash(): string | null {
  const match = /^#c=([0-9a-f-]{36})$/.exec(window.location.hash);
  return match ? match[1] : null;
}

export function App() {
  const theme = useTheme();
  const client = useQueryClient();
  const collections = useQuery({ queryKey: COLLECTIONS, queryFn: api.listCollections });
  const [selected, setSelected] = useState<string | null>(selectedFromHash);
  const [editing, setEditing] = useState<Collection | 'new' | null>(null);
  const [deleting, setDeleting] = useState<Collection | null>(null);
  const [orderError, setOrderError] = useState<unknown>(null);

  useEffect(() => {
    const onHash = () => setSelected(selectedFromHash());
    window.addEventListener('hashchange', onHash);
    return () => window.removeEventListener('hashchange', onHash);
  }, []);

  const select = (id: string | null) => {
    setSelected(id);
    history.replaceState(null, '', id ? `#c=${id}` : window.location.pathname);
  };

  const list = collections.data ?? [];
  useEffect(() => {
    if (!collections.data) return;
    if (selected && !collections.data.some(c => c.id === selected)) select(collections.data[0]?.id ?? null);
    else if (!selected && collections.data.length > 0) select(collections.data[0].id);
  }, [collections.data, selected]);

  const reorder = useMutation({
    mutationFn: (ids: string[]) => api.reorderCollections(ids),
    onMutate: ids => {
      setOrderError(null);
      const previous = client.getQueryData<Collection[]>(COLLECTIONS);
      if (previous) client.setQueryData(COLLECTIONS, ids.map(id => previous.find(c => c.id === id)!));
      return previous;
    },
    onError: (e, _ids, previous) => { setOrderError(e); if (previous) client.setQueryData(COLLECTIONS, previous); },
    onSettled: () => client.invalidateQueries({ queryKey: COLLECTIONS }),
  });
  const moveCollection = (from: number, to: number) => reorder.mutate(move(list, from, to).map(c => c.id));
  const drag = useDragReorder(moveCollection);
  const current = list.find(c => c.id === selected) ?? null;

  return (
    <Box sx={{ display: 'flex', height: '100%' }}>
      <GlobalStyles styles={{
        ':root': {
          '--yosuga-grid': theme.palette.divider,
          '--yosuga-header': theme.palette.mode === 'dark' ? '#23262b' : '#f3f5f8',
          '--yosuga-accent': theme.palette.primary.main,
          '--yosuga-error': theme.palette.error.main,
          '--yosuga-muted': theme.palette.text.secondary,
        },
      }} />
      <Box component="nav" aria-label="Collection一覧" sx={{
        width: 264, flexShrink: 0, borderRight: 1, borderColor: 'divider', display: 'flex', flexDirection: 'column',
        bgcolor: theme.palette.mode === 'dark' ? '#1b1d21' : '#fafbfc',
      }}>
        <Stack direction="row" sx={{ alignItems: 'center', px: 2, py: 1.5 }}>
          <Typography variant="h6" component="h1" sx={{ flexGrow: 1, fontWeight: 700 }}>Yosuga</Typography>
          <Tooltip title="Collectionを追加">
            <IconButton aria-label="Collectionを追加" onClick={() => setEditing('new')}><Add /></IconButton>
          </Tooltip>
        </Stack>
        <Divider />
        {collections.isPending && <Box sx={{ p: 2 }}><CircularProgress size={20} /></Box>}
        {collections.isError && <Alert severity="error" sx={{ m: 1 }} action={
          <Button color="inherit" onClick={() => collections.refetch()}>再試行</Button>}>
          {errorText(collections.error)}
        </Alert>}
        {orderError !== null && <Alert severity="error" sx={{ m: 1 }} onClose={() => setOrderError(null)}>
          {errorText(orderError)}
        </Alert>}
        <List dense sx={{ overflowY: 'auto', flexGrow: 1 }}>
          {list.map((collection, index) => (
            <ListItem key={collection.id} disablePadding {...drag.props(index)}
              className={drag.overIndex === index ? 'drag-over' : undefined}
              secondaryAction={collection.id === selected ? (
                <Stack direction="row">
                  <MoveButtons index={index} count={list.length} onMove={moveCollection} label="Collection"
                    disabled={reorder.isPending} />
                  <Tooltip title="名前と説明を編集">
                    <IconButton size="small" aria-label={`${collection.name}を編集`} onClick={() => setEditing(collection)}>
                      <EditOutlined fontSize="inherit" />
                    </IconButton>
                  </Tooltip>
                  <Tooltip title="削除">
                    <IconButton size="small" aria-label={`${collection.name}を削除`} onClick={() => setDeleting(collection)}>
                      <DeleteOutline fontSize="inherit" />
                    </IconButton>
                  </Tooltip>
                </Stack>
              ) : undefined}>
              <ListItemButton selected={collection.id === selected} onClick={() => select(collection.id)}
                sx={{ pr: collection.id === selected ? 17 : 2, '&.Mui-selected': { bgcolor: alpha(theme.palette.primary.main, 0.14) } }}>
                <DragIndicator fontSize="small" sx={{ color: 'text.disabled', mr: 0.5, cursor: 'grab' }} />
                <ListItemText primary={collection.name} secondary={collection.description || undefined}
                  slotProps={{ primary: { noWrap: true }, secondary: { noWrap: true } }} />
              </ListItemButton>
            </ListItem>
          ))}
        </List>
        {collections.isSuccess && list.length === 0 && (
          <Typography variant="body2" color="text.secondary" sx={{ p: 2 }}>
            Collectionがありません。右上の＋から追加してください。
          </Typography>
        )}
      </Box>
      <Box component="main" sx={{ flexGrow: 1, minWidth: 0, display: 'flex', flexDirection: 'column' }}>
        {current
          ? <CollectionView key={current.id} collection={current} />
          : <Box sx={{ p: 4 }}><Typography color="text.secondary">Collectionを選択してください。</Typography></Box>}
      </Box>
      {editing !== null && (
        <CollectionDialog collection={editing === 'new' ? null : editing} onClose={() => setEditing(null)}
          onSaved={saved => { client.invalidateQueries({ queryKey: COLLECTIONS }); select(saved.id); setEditing(null); }} />
      )}
      <ConfirmDialog open={deleting !== null} title="Collectionの削除" onClose={() => setDeleting(null)}
        onConfirm={async () => {
          await api.deleteCollection(deleting!.id);
          await client.invalidateQueries({ queryKey: COLLECTIONS });
        }}>
        <Typography>
          「{deleting?.name}」と、そのField・Record・値をすべて削除します。この操作は元に戻せません。
        </Typography>
      </ConfirmDialog>
    </Box>
  );
}

const collectionSchema = z.object({
  name: z.string().trim().min(1, '名前を入力してください。'),
  description: z.string(),
});

function CollectionDialog({ collection, onClose, onSaved }: {
  collection: Collection | null; onClose: () => void; onSaved: (c: Collection) => void;
}) {
  const [error, setError] = useState<unknown>(null);
  const { register, handleSubmit, formState } = useForm<z.infer<typeof collectionSchema>>({
    resolver: zodResolver(collectionSchema),
    defaultValues: { name: collection?.name ?? '', description: collection?.description ?? '' },
  });
  const submit = handleSubmit(async ({ name, description }) => {
    setError(null);
    try {
      onSaved(collection
        ? await api.updateCollection(collection.id, { name, description })
        : await api.createCollection(name, description));
    } catch (e) {
      setError(e);
    }
  });
  return (
    <Dialog open onClose={() => !formState.isSubmitting && onClose()} maxWidth="sm" fullWidth>
      <form onSubmit={submit} noValidate>
        <DialogTitle>{collection ? 'Collectionの編集' : 'Collectionの追加'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField label="名前" autoFocus required {...register('name')}
              error={!!formState.errors.name} helperText={formState.errors.name?.message} />
            <TextField label="説明" multiline minRows={2} {...register('description')} />
            {error !== null && <Alert severity="error">{errorText(error)}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose} disabled={formState.isSubmitting}>キャンセル</Button>
          <Button type="submit" variant="contained" disabled={formState.isSubmitting}>保存</Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
