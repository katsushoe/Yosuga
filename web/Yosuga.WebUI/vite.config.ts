import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';

// Development only: forward API calls to a running Yosuga server.
// The server accepts only its own Host/Origin, so both headers are rewritten.
const server = process.env.YOSUGA_SERVER ?? 'http://127.0.0.1:18765';

export default defineConfig({
  plugins: [react()],
  build: { chunkSizeWarningLimit: 1024 },
  server: {
    proxy: {
      '/api': {
        target: server,
        changeOrigin: true,
        configure: proxy => {
          proxy.on('proxyReq', request => {
            if (request.getHeader('origin')) request.setHeader('origin', server);
          });
        },
      },
    },
  },
});
