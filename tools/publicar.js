// Publica una versión nueva:  npm run publicar "Notas de la versión"
// Compila PC + Android en una ruta corta, sube instalador, zip y APK a GitHub Releases y actualiza manifest.json.
// Con --solo-compilar no sube nada.
const { spawn, execFileSync } = require('child_process');
const crypto = require('crypto');
const fs = require('fs');
const os = require('os');
const path = require('path');

const REPO = 'cristiancordova1207/Raid-Alert-Releases';
const ROOT = path.resolve(__dirname, '..');
const VERSION = require('../package.json').version;
const args = process.argv.slice(2), only = args.includes('--solo-compilar');
const NOTES = args.find((a) => !a.startsWith('--')) || `Raid Alert ${VERSION}`;
const B = path.join(os.tmpdir(), 'raid-build'), files = path.join(B, 'files');
const gh = (...a) => execFileSync('gh', a, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
const run = (cmd, a, cwd) => new Promise((ok, bad) => {
  let out = '';
  const p = spawn(cmd, a, { cwd, windowsHide: true });
  p.stdout.on('data', (d) => (out += d)); p.stderr.on('data', (d) => (out += d));
  p.on('close', (c) => (c ? bad(new Error(`${cmd} falló:\n${out.slice(-3000)}`)) : ok()));
});
function makensis() {
  const base = path.join(process.env.LOCALAPPDATA, 'electron-builder', 'Cache');
  const hit = fs.readdirSync(base, { recursive: true }).find((f) => /[\\/]Bin[\\/]makensis\.exe$/i.test(f));
  if (!hit) throw new Error('No encuentro makensis (lo descarga electron-builder)');
  return path.join(base, hit);
}

(async () => {
  console.log(`=== Compilando ${VERSION}`);
  fs.rmSync(B, { recursive: true, force: true });
  fs.mkdirSync(files, { recursive: true });
  const code = VERSION.split('.').reduce((n, x) => n * 100 + Number(x), 0);
  await Promise.all([
    run('dotnet', ['publish', path.join(ROOT, 'PC'), '-c', 'Release', '-r', 'win-x64', '--self-contained', '-o', files, `-p:Version=${VERSION}`,
      '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true', '-p:DebugType=none']),
    run('java', ['-classpath', path.join(ROOT, 'Android/gradle/wrapper/gradle-wrapper.jar'), 'org.gradle.wrapper.GradleWrapperMain', 'assembleRelease', '--console=plain', `-PappVersion=${VERSION}`, `-PappCode=${code}`], path.join(ROOT, 'Android')),
  ]);
  const setup = path.join(B, 'Raid-Alert-Setup.exe'), apk = path.join(B, 'Raid-Alert.apk');
  const zipName = `Raid-Alert-${VERSION}.zip`, zip = path.join(B, zipName);
  fs.copyFileSync(path.join(ROOT, 'Android/app/build/outputs/apk/release/app-release.apk'), apk);
  await run(makensis(), ['/V2', '/INPUTCHARSET', 'UTF8', `/DVERSION=${VERSION}`, `/DFILES=${files}`, `/DOUT=${setup}`, `/DICON=${path.join(ROOT, 'PC/icon.ico')}`, path.join(ROOT, 'tools/instalador.nsi')]);
  execFileSync(path.join(process.env.SystemRoot, 'System32', 'tar.exe'), ['-a', '-c', '-f', zip, '-C', files, '.']);
  fs.mkdirSync(path.join(ROOT, 'dist'), { recursive: true });
  for (const f of [setup, apk]) fs.copyFileSync(f, path.join(ROOT, 'dist', path.basename(f)));
  for (const f of [setup, zip, apk]) console.log(path.basename(f), (fs.statSync(f).size / 1e6).toFixed(1) + ' MB');
  if (only) return;

  console.log('=== GitHub');
  try { gh('repo', 'view', REPO); } catch { gh('repo', 'create', REPO, '--public', '--add-readme', '-d', 'Raid Alert: instalador, APK y actualizaciones'); }
  const tag = 'v' + VERSION;
  let exists = true;
  try { gh('release', 'view', tag, '--repo', REPO); } catch { exists = false; }
  if (exists) gh('release', 'upload', tag, setup, zip, apk, '--clobber', '--repo', REPO);
  else gh('release', 'create', tag, setup, zip, apk, '--repo', REPO, '--title', `Raid Alert ${VERSION}`, '--notes', NOTES, '--latest');
  const sha256 = crypto.createHash('sha256').update(fs.readFileSync(zip)).digest('hex');
  const manifest = { launcher: { version: VERSION, size: fs.statSync(zip).size, sha256, notes: NOTES, url: `https://github.com/${REPO}/releases/download/${tag}/${zipName}` } };
  let sha = '';
  try { sha = gh('api', `repos/${REPO}/contents/manifest.json`, '-q', '.sha').trim(); } catch {}
  gh('api', '-X', 'PUT', `repos/${REPO}/contents/manifest.json`, '-f', `message=Raid Alert ${VERSION}`,
    '-f', `content=${Buffer.from(JSON.stringify(manifest, null, 1)).toString('base64')}`, ...(sha ? ['-f', `sha=${sha}`] : []));
  fs.rmSync(B, { recursive: true, force: true });
  console.log(`Listo: https://github.com/${REPO}/releases/latest/download/Raid-Alert-Setup.exe`);
})().catch((e) => { console.error(e.message); process.exit(1); });
