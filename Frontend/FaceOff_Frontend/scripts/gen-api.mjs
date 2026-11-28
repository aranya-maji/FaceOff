import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { execSync } from 'node:child_process';

const __dirname = dirname(fileURLToPath(import.meta.url));
const projectRoot = resolve(__dirname, '..');
const outputDir = resolve(projectRoot, 'src/api');
const outputFile = resolve(outputDir, 'generated.ts');
const swaggerPath = resolve(projectRoot, 'openapi.json');
const swaggerUrl = 'https://localhost:7182/swagger/v1/swagger.json';

mkdirSync(outputDir, { recursive: true });

try {
  const response = await fetch(swaggerUrl, { dispatcher: undefined });

  if (response.ok) {
    const content = await response.text();
    writeFileSync(swaggerPath, content, 'utf8');
  }
} catch {
  // If the backend is not running yet, keep the temporary local OpenAPI file in place.
}

if (!existsSync(swaggerPath)) {
  writeFileSync(
    swaggerPath,
    JSON.stringify({
      openapi: '3.0.0',
      info: {
        title: 'FaceOff API (temporary)',
        version: '1.0.0',
      },
      paths: {},
      components: { schemas: {} },
    }, null, 2),
  );
}

execSync(`npx openapi-typescript "${swaggerPath}" --output "${outputFile}"`, {
  stdio: 'inherit',
  cwd: projectRoot,
  shell: true,
});
