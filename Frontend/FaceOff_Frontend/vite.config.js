import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';
import tailwindcss from '@tailwindcss/vite';
export default defineConfig({
    plugins: [react(), tailwindcss()],
    server: {
        port: 5173,
        proxy: {
            '/api': {
                target: 'https://localhost:7182',
                changeOrigin: true,
                secure: false,
            },
            '/hubs': {
                target: 'https://localhost:7182',
                changeOrigin: true,
                secure: false,
                ws: true,
            },
            '/hub': {
                target: 'https://localhost:7182',
                changeOrigin: true,
                secure: false,
                ws: true,
            },
            '/signalr': {
                target: 'https://localhost:7182',
                changeOrigin: true,
                secure: false,
                ws: true,
            },
        },
    },
});
