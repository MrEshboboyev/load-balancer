import { defineConfig } from '@playwright/test'

export default defineConfig({
  testDir: './tests',
  workers: 1,
  timeout: 30000,
  use: {
    actionTimeout: 5000,
    baseURL: 'http://127.0.0.1:5080',
    launchOptions: { executablePath: process.env.CHROMIUM_PATH }
  }
})
