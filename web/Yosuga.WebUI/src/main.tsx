import { createRoot } from 'react-dom/client';

const root = document.getElementById('root');

if (!root) {
  throw new Error('Yosuga root element is missing.');
}

createRoot(root).render(<main><h1>Yosuga</h1></main>);
