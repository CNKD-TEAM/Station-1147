// SPDX-FileCopyrightText: 2026 CNKD
// SPDX-License-Identifier: FSL-1.1-MIT
import { defineConfig } from 'vite'
import vue from '@vitejs/plugin-vue'

export default defineConfig({
  plugins: [vue()],
  base: '/v2/',
  build: { outDir: '../Station.Center/wwwroot/v2', emptyOutDir: true,
    rollupOptions:{input:['index.html','audit.html','fleet.html']} }
})
