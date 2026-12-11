import { useEffect, useRef, useState, type ReactNode, type KeyboardEvent as ReactKeyboardEvent } from 'react';
import { createRoot } from 'react-dom/client';
import {
  GlassAlert, GlassBackdrop, GlassButton, GlassDialog, GlassProgress, GlassProvider, GlassSegmentedControl, GlassSlider,
  GlassStepper, GlassSwitch, GlassToolbar, GroupBox, RadioGroup, Screen, Text, TextField, ToolbarGroup, ToolbarSpacer,
} from '@ttqtt/liquid-glass-react';
import '@ttqtt/liquid-glass-react/style.css';
import './app.css';

type Preset = 'Balanced' | 'Quality' | 'Custom';
type Setting = 'intro' | 'overlay' | 'neural';
type Video = { Resolution: string; Dlss: string; Texture: string; Frames: number; Limit: number };
type Binding = { name: string; label: string; category: string; value: string };
type Installation = {
  state: 'running' | 'cancelling' | 'success' | 'failed' | 'cancelled';
  message: string;
  received: number | null;
  total: number | null;
};
type Storage = {
  total: number;
  cache: number;
  logs: number;
  backups: number;
  gameData: number;
  downloads: number;
  oldCache: number;
  oldCount: number;
  driverKnown: boolean;
};
type IconName = 'archive' | 'settings' | 'folder' | 'speed' | 'spark' | 'resolution'
  | 'start' | 'stop' | 'logs' | 'download' | 'external';
type State = {
  type: 'state';
  path: string;
  pathError: string | null;
  status: string;
  statusTone: 'neutral' | 'ready' | 'working' | 'error';
  busy: boolean;
  needsRuntime: boolean;
  runtimeUpdate: boolean;
  runtimeUpdatePrompt: { current: string; latest: string } | null;
  launcherUpdate: string | null;
  launcherUpdatePrompt: string | null;
  checkingUpdates: boolean;
  updateCheckStatus: string | null;
  latestRuntime: string;
  releaseEdition: boolean;
  canLaunch: boolean;
  canExit: boolean;
  gameRunning: boolean;
  confirmExit: boolean;
  preset: Preset;
  intro: boolean;
  video: Video;
  customVideo: Video | null;
  resolutions: string[];
  maxFrames: number;
  keyboard: boolean;
  keyboardBindings: { actions: Binding[]; driving: boolean } | null;
  keyboardFeedback: string | null;
  overlay: boolean;
  neural: boolean;
  neuralReady: boolean;
  neuralRepair: boolean;
  neuralAddons: boolean;
  installation: Installation | null;
  storage: Storage | null;
  storageBusy: boolean;
  storageMessage: string | null;
  storageError: boolean;
  backupLimit: number;
  backupStatus: string | null;
  backups: { name: string; date: string }[];
  savedPreferences: boolean;
  preferencesSaveError: string | null;
  dark: boolean;
  reduceTransparency: boolean;
  forceContrast: boolean;
  reduceMotion: boolean;
};
type Command = {
  Action: 'ready' | 'path' | 'preset' | 'setting' | 'browse' | 'backups' | 'logs'
    | 'release' | 'import' | 'download' | 'launch' | 'exit' | 'answer-exit' | 'focus-game'
    | 'backup-folder' | 'backup-limit' | 'restore-backup' | 'neural-folder' | 'neural-download' | 'neural-library'
    | 'custom-video' | 'input-mode' | 'key-menu' | 'key-binding' | 'keyboard-driving'
    | 'install-cancel' | 'install-retry' | 'storage' | 'clean-old-pipelines' | 'dismiss-runtime-update'
    | 'check-updates' | 'dismiss-launcher-update' | 'install-launcher-update';
  Value?: string;
  Checked?: boolean;
  Video?: Video;
  Key?: string;
};
type WebView = {
  postMessage(message: Command): void;
  addEventListener(type: 'message', listener: (event: MessageEvent<State>) => void): void;
  removeEventListener(type: 'message', listener: (event: MessageEvent<State>) => void): void;
};

const webview = (window as Window & { chrome?: { webview?: WebView } }).chrome?.webview;
const send = (Action: Command['Action'], Value?: string, Checked?: boolean, details?: Pick<Command, 'Video' | 'Key'>) =>
  webview?.postMessage({ Action, Value, Checked, ...details });

const presets: { value: Preset; title: string; detail: string; icon: IconName }[] = [
  { value: 'Balanced', title: '流畅优先', detail: '1080p · DLSS 平衡 · 纹理低一档', icon: 'speed' },
  { value: 'Quality', title: '画质优先', detail: '1080p · DLSS 质量 · 完整纹理', icon: 'spark' },
];

const glyphs: Record<IconName, ReactNode> = {
  archive: <><path d="M4 8h16M5.5 8v11h13V8M4 5h16v3H4zM10 12h4" /></>,
  settings: <><path d="M10 3h4l.6 2.5 2 .9L19 5.2l2 3.5-1.8 1.7v2.4l1.8 1.7-2 3.5-2.4-.8-2 .9L14 21h-4l-.6-2.7-2-.9-2.4.8-2-3.5L4.8 13v-2.4L3 8.7l2-3.5 2.4 1.2 2-.9L10 3Z" /><circle cx="12" cy="12" r="3.2" /></>,
  folder: <path d="M3 7h6l2 2h10v10H3z" />,
  speed: <path d="M4 17a8 8 0 1 1 16 0M12 16l4-5M4 17h.2m15.6 0h.2" />,
  spark: <path d="M12 2.5l2.4 6.1 6.1 2.4-6.1 2.4-2.4 6.1-2.4-6.1-6.1-2.4 6.1-2.4z" />,
  resolution: <path d="M4 10V4h6m4 0h6v6m0 4v6h-6m-4 0H4v-6" />,
  start: <path d="m8 5 11 7-11 7z" fill="currentColor" stroke="none" />,
  stop: <rect x="6" y="6" width="12" height="12" rx="2" />,
  logs: <path d="M6 3h8l4 4v14H6zM14 3v5h4M9 12h6m-6 4h6" />,
  download: <path d="M12 3v11m-4-4 4 4 4-4M4 15v5h16v-5" />,
  external: <path d="M13 5h6v6m0-6-8 8m-1-6H5v12h12v-5" />,
};

function Icon({ name }: { name: IconName }) {
  return <svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor"
    strokeWidth="1.65" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{glyphs[name]}</svg>;
}

function Launcher() {
  const [state, setState] = useState<State | null>(null);
  const [draft, setDraft] = useState('');
  const [settings, setSettings] = useState(false);
  const [backupOpen, setBackupOpen] = useState(false);
  const [videoOpen, setVideoOpen] = useState(false);
  const [keysOpen, setKeysOpen] = useState(false);
  const canShowUpdate = !settings && !backupOpen && !videoOpen && !keysOpen && !state?.confirmExit;
  const update = canShowUpdate ? state?.runtimeUpdatePrompt : null;
  const launcherUpdate = canShowUpdate && !update ? state?.launcherUpdatePrompt : null;

  useEffect(() => {
    const receive = (event: MessageEvent<State>) => {
      if (event.data?.type === 'state') setState(event.data);
    };
    webview?.addEventListener('message', receive);
    send('ready');
    return () => webview?.removeEventListener('message', receive);
  }, []);

  useEffect(() => { if (state) setDraft(state.path); }, [state?.path]);

  useEffect(() => {
    const shortcut = (event: KeyboardEvent) => {
      if (!state || !event.ctrlKey || event.altKey || event.metaKey || state.confirmExit || update || launcherUpdate || backupOpen || videoOpen || keysOpen) return;
      if (event.key === ',') {
        event.preventDefault();
        if (!event.repeat) setSettings(open => !open);
      }
      if (event.key.toLowerCase() === 'o' && !state.busy && !settings) {
        event.preventDefault();
        if (!event.repeat) send('browse');
      }
    };
    window.addEventListener('keydown', shortcut);
    return () => window.removeEventListener('keydown', shortcut);
  }, [settings, backupOpen, videoOpen, keysOpen, state?.busy, state?.confirmExit, update, launcherUpdate, !!state]);

  const dark = state?.dark ?? true;
  const commitPath = (value: string) => {
    const path = value.trim();
    if (state && path !== state.path) send('path', path);
  };
  const launchLabel = state?.needsRuntime ? (state.releaseEdition ? '准备并启动' : '安装 Larp') : '启动游戏';
  const resolution = (state?.video.Resolution ?? '1920x1080').replace('x', ' × ');
  const footer = (
    <div className="dock-position">
      <GlassToolbar className="launch-toolbar" aria-label="启动操作">
        <ToolbarGroup className="launch-dock" backdropTone={dark ? 'dark' : 'light'} radius={25}>
          <div className="output">
            <Text as="div" variant="headline" tabular>{resolution} 输出</Text>
            <Text as="div" variant="footnote" tone="secondary">
              {state?.video.Limit ?? 30} FPS 上限 · {state?.keyboard ? '键盘模式' : '手柄模式'}
              {!!state?.video.Frames && ' · ' + state.video.Frames + '× 帧生成'}{state?.neural ? ' · DLSS 5 实验' : ''}
            </Text>
          </div>
          <ToolbarSpacer variant="flexible" />
          {!state?.gameRunning && <GlassButton id="custom-video-button" className="custom-action" variant="gray"
            icon={<Icon name="resolution" />} aria-haspopup="dialog" aria-expanded={videoOpen}
            disabled={!state || state.busy} onClick={() => setVideoOpen(true)}>
            {state?.preset === 'Custom' ? '自定义已启用' : '自定义画质'}
          </GlassButton>}
          {state?.gameRunning && <GlassButton variant="gray" icon={<Icon name="stop" />} disabled={!state.canExit}
            onClick={() => send('exit')}>退出游戏</GlassButton>}
          <GlassButton className="launch-action" controlSize="large" variant="glassProminent" tint="#bfccff" tintContrast="#141a39"
            icon={<Icon name={state?.needsRuntime ? 'download' : 'start'} />} disabled={!state?.gameRunning && !state?.canLaunch}
            onClick={() => state?.gameRunning ? send('focus-game') : send('launch', draft.trim())}>
            {state?.gameRunning ? '返回游戏' : launchLabel}
          </GlassButton>
        </ToolbarGroup>
      </GlassToolbar>
    </div>
  );

  return (
    <GlassProvider theme={dark ? 'dark' : 'light'} platform="desktop" enableSvgAuto
      transparency={state?.reduceTransparency ? 'opaque' : 'system'} motion={state?.reduceMotion ? 'reduced' : 'system'}
      contrast={state?.forceContrast ? 'more' : 'system'}
      strings={{ close: '关闭', cancel: '取消', moreToolbarItems: '更多操作' }}>
      <Screen className="launcher-screen" data-theme={dark ? 'dark' : 'light'} data-ready={!!state}
        edge="none" inset={0} bottom={footer}>
        <div className="coastal-scene" aria-hidden="true" />
        <main className="launcher-content">
          <header className="hero">
            <GlassBackdrop className="hero-tools" tone="dark">
              <GlassToolbar aria-label="启动器工具">
                <ToolbarGroup className="hero-toolbar" material="clear" radius="pill" refraction={28} chroma>
                  <GlassButton icon={<Icon name="archive" />} disabled={!state} aria-haspopup="dialog"
                    aria-expanded={backupOpen} onClick={() => { setBackupOpen(true); send('backups'); }}>存档备份</GlassButton>
                  <GlassButton id="settings-button" icon={<Icon name="settings" />} aria-haspopup="dialog"
                    aria-expanded={settings} aria-keyshortcuts="Control+," disabled={!state}
                    onClick={() => setSettings(true)}>设置</GlassButton>
                </ToolbarGroup>
              </GlassToolbar>
            </GlassBackdrop>
            <div className="hero-heading">
              <Text as="h1" className="game-title" variant="largeTitle">Xbox 启动器</Text>
              <Text as="p" className="game-hardware" variant="subhead">
                {state?.releaseEdition ? 'NVIDIA RTX · Xbox Series S 配置' : 'RTX 4060 Laptop · 8 GB · Xbox Series S'}
              </Text>
              <div className="game-status" data-tone={state?.statusTone ?? 'neutral'} role="status">
                <span className="status-dot" aria-hidden="true" />
                <Text as="span" variant="footnote">{state?.status ?? '正在连接启动器…'}</Text>
              </div>
              {state && !settings && !state.gameRunning && <InstallationFeedback state={state} inline />}
            </div>
          </header>

          <RadioGroup className="preset-grid" label="画质预设" name="preset" orientation="horizontal"
            value={state?.preset ?? 'Balanced'} onValueChange={value => send('preset', value)}
            options={presets.map(item => ({
              value: item.value,
              disabled: !state || state.busy,
              label: <span className="preset-option">
                <span className="preset-icon"><Icon name={item.icon} /></span>
                <span className="preset-copy">
                  <Text variant="headline">{item.title}</Text>
                  <Text variant="footnote" tone="secondary">{item.detail}</Text>
                </span>
              </span>,
            }))} />

          <section className="directory">
            <TextField id="game-directory" className="directory-field" label="游戏目录" value={draft}
              autoComplete="off" spellCheck={false} disabled={!state || state.busy}
              leading={<Icon name="folder" />}
              trailing={<GlassButton variant="gray" controlSize="small" disabled={!state || state.busy}
                aria-keyshortcuts="Control+O" onClick={() => send('browse')}>选择目录</GlassButton>}
              onChange={(event: React.ChangeEvent<HTMLInputElement>) => setDraft(event.target.value)}
              onBlur={event => commitPath(event.currentTarget.value)}
              onKeyDown={(event: React.KeyboardEvent<HTMLInputElement>) => {
                if (event.key === 'Enter') { event.preventDefault(); event.currentTarget.blur(); }
              }} />
            {!settings && state?.preferencesSaveError && <Text as="p" tone="destructive" role="alert">
              启动器设置保存失败。{state.preferencesSaveError}
            </Text>}
          </section>
        </main>
      </Screen>

      {state && <SettingsDialog state={state} open={settings} onOpenChange={setSettings}
        openKeys={() => { send('key-menu'); setKeysOpen(true); }} />}
      {state && keysOpen && <KeyBindingsDialog state={state} close={() => setKeysOpen(false)} />}
      {state && videoOpen && <VideoDialog state={state} close={() => setVideoOpen(false)} />}
      {state && backupOpen && <BackupsDialog state={state} close={() => setBackupOpen(false)} />}
      {update && <GlassAlert open title={`Larp ${update.latest} 可更新`}
        message={`当前版本为 ${update.current}。暂不更新时可以继续启动，之后也能在设置里更新。新版本首次运行可能重新编译着色器。`}
        actions={[
          { key: 'later', label: '暂不更新', role: 'cancel', onSelect: () => send('dismiss-runtime-update') },
          { key: 'update', label: '立即更新', role: 'default', onSelect: () => send('download') },
        ]} />}
      {launcherUpdate && <GlassAlert open title={`启动器 ${launcherUpdate} 已发布`}
        message="下载并校验新版后，启动器会自动重启。"
        actions={[
          { key: 'later', label: '稍后提醒', role: 'cancel', onSelect: () => send('dismiss-launcher-update') },
          { key: 'update', label: '更新并重启', role: 'default', onSelect: () => send('install-launcher-update') },
        ]} />}
      <GlassAlert open={!!state?.confirmExit} title="游戏仍在运行"
        message="游戏在 5 秒内没有退出。强制结束可能丢失尚未保存的进度。"
        actions={[
          { key: 'cancel', label: '继续等待', role: 'cancel', onSelect: () => send('answer-exit', undefined, false) },
          { key: 'force', label: '强制结束', role: 'destructive', onSelect: () => send('answer-exit', undefined, true) },
        ]} />
    </GlassProvider>
  );
}

function BackupsDialog({ state, close }: { state: State; close(): void }) {
  const [choice, setChoice] = useState('');
  const [confirm, setConfirm] = useState(false);
  const [limit, setLimit] = useState<number | null>(null);
  const selection = state.backups.find(file => file.name === choice);
  return (
    <>
      <GlassDialog className="settings-dialog backup-dialog" open title="存档备份"
        description="备份按保存时间排列。超出保留数量时，自动清理最早的备份。"
        onOpenChange={open => { if (!open) close(); }}>
        <div className="backup-controls">
          <Text variant="subhead" emphasized>最多保留</Text>
          <GlassStepper value={state.backupLimit} min={1} max={50} disabled={state.busy}
            aria-label="最多保留的存档备份数" formatValue={value => value + ' 份'}
            decrementLabel="减少保留数量" incrementLabel="增加保留数量"
            onValueChange={value => value < state.backups.length ? setLimit(value) : send('backup-limit', String(value))} />
        </div>
        {state.backups.length > 0 ? (
          <RadioGroup className="backup-list" label="可恢复的备份" value={selection?.name ?? ''} onValueChange={setChoice}
            options={state.backups.map(file => ({ value: file.name, label: file.date, description: file.name }))} />
        ) : <Text variant="subhead" tone="secondary">还没有备份。正常退出游戏后会自动备份。</Text>}
        <Text as="div" variant="footnote" tone="secondary" role="status">{state.backupStatus}</Text>
        <div className="settings-footer">
          <GlassButton variant="gray" icon={<Icon name="folder" />} onClick={() => send('backup-folder')}>打开备份目录</GlassButton>
          <GlassButton variant="glassProminent" disabled={!selection || state.busy}
            onClick={() => setConfirm(true)}>恢复选中存档</GlassButton>
        </div>
      </GlassDialog>
      {confirm && selection && (
        <GlassAlert open title="恢复选中存档？"
          message={selection.date + ' 的备份会替换当前存档。替换前的存档会另外保留。'}
          onOpenChange={open => { if (!open) setConfirm(false); }}
          actions={[
            { key: 'cancel', label: '取消', role: 'cancel' },
            { key: 'restore', label: '恢复存档', role: 'destructive', onSelect: () => send('restore-backup', selection.name) },
          ]} />
      )}
      {limit !== null && (
        <GlassAlert open title={`只保留最近 ${limit} 份备份？`}
          message={`最早的 ${state.backups.length - limit} 份备份会被删除。`}
          onOpenChange={open => { if (!open) setLimit(null); }}
          actions={[
            { key: 'cancel', label: '取消', role: 'cancel' },
            { key: 'apply', label: '应用并清理', role: 'destructive', onSelect: () => send('backup-limit', String(limit)) },
          ]} />
      )}
    </>
  );
}

function VideoDialog({ state, close }: { state: State; close(): void }) {
  const [video, setVideo] = useState(state.customVideo ?? state.video);
  const modes = [
    { value: 'performance', label: '性能' },
    { value: 'balanced', label: '平衡' },
    { value: 'quality', label: '质量' },
  ];
  if ((state.customVideo ?? state.video).Dlss === '0.833333') modes.push({ value: '0.833333', label: '83.3%' });
  const frameOptions = [0, ...Array.from({ length: Math.max(0, state.maxFrames - 1) }, (_, index) => index + 2)];
  const slider = <T extends string | number,>(name: string, key: keyof Video, options: { value: T; label: string }[]) => {
    const selected = Math.max(0, options.findIndex(option => option.value === video[key]));
    return (
      <div className="video-row">
        <div className="video-label">
          <Text variant="subhead" emphasized>{name}</Text>
          <Text variant="footnote" tone="secondary">{options[selected].label}</Text>
        </div>
        <GlassSlider name={key} aria-label={name} value={selected} min={0} max={options.length - 1} marks
          formatValue={value => options[value]?.label ?? ''}
          onValueChange={index => setVideo(previous => ({ ...previous, [key]: options[index].value }))} />
        <div className="slider-labels" aria-hidden="true">
          <span>{options[0].label}</span><span>{options.at(-1)?.label}</span>
        </div>
      </div>
    );
  };
  return (
    <GlassDialog className="settings-dialog video-dialog" open title="自定义画质"
      description="保存后应用到下次启动。分辨率指游戏输出尺寸，帧率上限指原始帧。"
      onOpenChange={open => { if (!open) close(); }}>
      <GroupBox title="图像" radius={18} padding={0}>
        {slider('输出分辨率', 'Resolution', state.resolutions.map(value => ({ value, label: value.replace('x', ' × ') })))}
        {slider('DLSS 超分辨率', 'Dlss', modes)}
        {slider('纹理等级', 'Texture', [
          { value: '2 levels down', label: '降低两档' }, { value: '1 level down', label: '降低一档' }, { value: 'full', label: '完整纹理' },
        ])}
      </GroupBox>
      <GroupBox title="帧率" radius={18} padding={0}>
        {frameOptions.length > 1 ? slider('帧生成倍率', 'Frames', frameOptions.map(value => ({ value, label: value ? value + '×' : '关闭' })))
          : <Text as="p" className="video-unavailable" variant="footnote">当前显卡不支持 DLSS 帧生成</Text>}
        {slider('原始帧率上限', 'Limit', [30, 40, 60].map(value => ({ value, label: value + ' FPS' })))}
      </GroupBox>
      <div className="settings-footer">
        <GlassButton variant="gray" onClick={close}>取消</GlassButton>
        <GlassButton variant="glassProminent" disabled={state.busy}
          onClick={() => { send('custom-video', undefined, undefined, { Video: video }); close(); }}>保存并使用</GlassButton>
      </div>
    </GlassDialog>
  );
}

const namedKeys: Record<string, string> = {
  ' ': 'Space', Control: 'Ctrl', Shift: 'Shift', Alt: 'Alt', Enter: 'Enter', Escape: 'Esc', Tab: 'Tab',
  Backspace: 'Backspace', CapsLock: 'CapsLock', ArrowUp: 'Up', ArrowDown: 'Down', ArrowLeft: 'Left', ArrowRight: 'Right',
  Insert: 'Insert', Delete: 'Delete', Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown',
};
const physicalKeys: Record<string, string> = {
  Minus: 'Minus', Equal: 'Equals', Comma: 'Comma', Period: 'Period', Slash: 'Slash', Semicolon: 'Semicolon',
  BracketLeft: 'LBracket', BracketRight: 'RBracket', Backslash: 'Backslash', Backquote: 'Grave', Quote: 'Quote',
  NumpadAdd: 'NumAdd', NumpadSubtract: 'NumSubtract', NumpadMultiply: 'NumMultiply', NumpadDivide: 'NumDivide',
  NumpadDecimal: 'NumDecimal',
};
const mouseKeys = ['Mouse1', 'Mouse3', 'Mouse2', 'Mouse4', 'Mouse5'];

function bindingKey(event: ReactKeyboardEvent) {
  if (/^Numpad[0-9]$/.test(event.code)) return 'Num' + event.code.slice(-1);
  if (/^(?:[a-z0-9]|F(?:[1-9]|1[012]))$/i.test(event.key)) return event.key.toUpperCase();
  return namedKeys[event.key] ?? physicalKeys[event.code];
}

function KeyBindingsDialog({ state, close }: { state: State; close(): void }) {
  const [capture, setCapture] = useState<Binding | null>(null);
  const [keyHint, setKeyHint] = useState('');
  const target = useRef<HTMLButtonElement>(null);
  useEffect(() => { if (capture) target.current?.focus(); }, [capture]);
  const bind = (key: string) => {
    if (!capture) return;
    send('key-binding', capture.name, undefined, { Key: key });
    setCapture(null);
  };
  const bindings = state.keyboardBindings?.actions ?? [];
  const categories = [...new Set(bindings.map(binding => binding.category))];
  return (
    <GlassDialog className="settings-dialog key-dialog" open title="自定义键位"
      description="点某项当前键位，再按下一个键或点击鼠标。更改在下次启动游戏时生效。"
      onOpenChange={open => { if (!open) close(); }}>
      <div className="key-toolbar">
        <GlassSwitch aria-label="键盘驾驶" label="键盘驾驶" disabled={state.busy || !state.keyboardBindings}
          checked={state.keyboardBindings?.driving ?? false} onCheckedChange={checked => send('keyboard-driving', undefined, checked)} />
        <Text variant="footnote" tone="secondary" role="status">{state.keyboardFeedback}</Text>
      </div>
      {capture && <div className="key-capture">
        <Text as="p" variant="headline">{capture.label}</Text>
        <GlassButton ref={target} className="capture-target" variant="tinted"
          onKeyDown={event => {
            event.preventDefault();
            event.stopPropagation();
            if (event.repeat) return;
            const key = bindingKey(event);
            if (key) bind(key);
            else setKeyHint('这个按键无法绑定，请换一个。');
          }}
          onPointerDown={event => {
            if (!mouseKeys[event.button]) return;
            event.preventDefault();
            bind(mouseKeys[event.button]);
          }}
          onContextMenu={event => event.preventDefault()}>
          按键或在这里点击鼠标
        </GlassButton>
        <GlassButton variant="gray" onClick={() => bind('')}>恢复默认</GlassButton>
        <GlassButton variant="gray" onClick={() => bind('none')}>解除绑定</GlassButton>
        <GlassButton variant="gray" onClick={() => setCapture(null)}>取消</GlassButton>
        {keyHint && <Text variant="footnote" role="status">{keyHint}</Text>}
      </div>}
      <div className="key-list" hidden={!!capture} tabIndex={0} aria-label="可自定义的键位">
        {categories.map(category => <GroupBox key={category} title={category} radius={16} padding={0}>
          {bindings.filter(binding => binding.category === category).map(binding =>
            <div className="binding-row" key={binding.name}>
              <Text variant="subhead">{binding.label}</Text>
              <GlassButton variant="gray" data-action={binding.name} disabled={state.busy}
                aria-label={binding.label + '键位'} onClick={() => { setKeyHint(''); setCapture(binding); }}>
                {binding.value.toLowerCase() === 'none' || binding.value.toLowerCase() === 'unbound' ? '未绑定' : binding.value}
              </GlassButton>
            </div>)}
        </GroupBox>)}
      </div>
      <div className="settings-footer">
        <GlassButton variant="glassProminent" onClick={close}>完成</GlassButton>
      </div>
    </GlassDialog>
  );
}

function formatBytes(bytes: number) {
  if (bytes >= 1024 ** 3) return (bytes / 1024 ** 3).toFixed(2) + ' GiB';
  if (bytes >= 1024 ** 2) return (bytes / 1024 ** 2).toFixed(1) + ' MiB';
  if (bytes >= 1024) return (bytes / 1024).toFixed(1) + ' KiB';
  return bytes + ' B';
}

function InstallationFeedback({ state, inline = false }: { state: State; inline?: boolean }) {
  const installation = state.installation;
  if (!installation || (inline && installation.state === 'success')) return null;
  const { message, received, total } = installation;
  const active = installation.state === 'running' || installation.state === 'cancelling';
  const retry = installation.state === 'failed' || installation.state === 'cancelled';
  const determinate = received !== null && total !== null;
  return (
    <div className={inline ? 'install-feedback install-inline' : 'install-feedback runtime-feedback'} data-state={installation.state}>
      <div className="install-summary">
        {(!inline || state.status !== message || determinate) && <div className="install-copy">
          {(!inline || state.status !== message) && <Text as="span" variant="footnote"
            tone={installation.state === 'failed' ? 'destructive' : 'secondary'} role="status">{message}</Text>}
          {determinate && <Text as="span" variant="footnote" tone="secondary" tabular>
            {formatBytes(received)} / {formatBytes(total)} · {Math.floor(received * 100 / total)}%
          </Text>}
        </div>}
        {active && <GlassButton variant="gray" controlSize="small" disabled={installation.state === 'cancelling'}
          onClick={() => send('install-cancel')}>取消安装</GlassButton>}
        {retry && <GlassButton variant="gray" controlSize="small" disabled={state.busy}
          onClick={() => send('install-retry')}>重试安装</GlassButton>}
      </div>
      {active && <GlassProgress className="install-progress" aria-label={message} value={received ?? undefined}
        total={total ?? undefined} variant="bar" />}
    </div>
  );
}

function StorageSettings({ state, requestCleanup }: { state: State; requestCleanup(): void }) {
  const storage = state.storage;
  const other = storage ? storage.total - storage.cache - storage.gameData - storage.backups - storage.logs - storage.downloads : 0;
  const sizes = storage ? [
    ['缓存', storage.cache], ['游戏数据', storage.gameData], ['存档备份', storage.backups],
    ['日志', storage.logs], ['组件下载', storage.downloads], ['其他', Math.max(0, other)],
  ] as const : [];
  return (
      <GroupBox className="settings-section" title={storage ? '便携数据 · ' + formatBytes(storage.total) : '便携数据'}
        radius={18} padding={0}>
        <div className="storage-details">
          {storage && <dl className="storage-sizes">
            {sizes.map(([label, bytes]) => <div key={label}>
              <Text as="dt" variant="footnote" tone="secondary">{label}</Text>
              <Text as="dd" variant="subhead" tabular>{formatBytes(bytes)}</Text>
            </div>)}
          </dl>}
          {storage && <Text as="div" variant="footnote" tone="secondary">
            {storage.oldCount > 0 ? '旧驱动管线缓存 ' + formatBytes(storage.oldCache) :
              storage.driverKnown ? '没有待清理的旧驱动缓存' : '暂时无法确认当前显卡驱动版本'}
          </Text>}
          {(state.storageBusy || state.storageMessage) && <Text as="div" variant="footnote"
            tone={state.storageError ? 'destructive' : 'secondary'} role="status">
            {state.storageBusy ? '正在更新目录占用…' : state.storageMessage}
          </Text>}
          <div className="storage-actions">
            <GlassButton variant="gray" controlSize="small" icon={<Icon name="folder" />}
              onClick={() => send('logs')}>打开数据目录</GlassButton>
            <GlassButton variant="gray" controlSize="small" disabled={state.storageBusy}
              onClick={() => send('storage')}>重新统计</GlassButton>
            <GlassButton variant="gray" controlSize="small" disabled={!storage?.oldCount || state.busy || state.storageBusy}
              onClick={requestCleanup}>清理旧驱动缓存</GlassButton>
          </div>
        </div>
      </GroupBox>
  );
}

function SettingsDialog({ state, open, onOpenChange, openKeys }: { state: State; open: boolean; onOpenChange(value: boolean): void; openKeys(): void }) {
  const [confirmCleanup, setConfirmCleanup] = useState(false);
  const storage = state.storage;
  const showInstallation = state.installation && (state.installation.state !== 'success' || state.installation.message === state.status);
  const installing = state.installation?.state === 'running' || state.installation?.state === 'cancelling';
  useEffect(() => {
    if (open && !installing) send('storage');
    if (!open) setConfirmCleanup(false);
  }, [open, installing]);
  const rows: { key: Setting; label: string; detail?: string; disabled?: boolean }[] = [
    { key: 'intro', label: '播放游戏开场动画' },
    { key: 'overlay', label: '启动时显示性能面板（F9）' },
    { key: 'neural', label: 'DLSS 5 神经渲染（实验）', disabled: !state.neural && !state.neuralReady,
      detail: state.neuralReady ? '初始工作分辨率 50% · Home 调整 · F8 临时切换'
        : state.neuralRepair ? '已有运行目录缺少文件，请先修复组件。'
          : '可在下方一键安装。需要 NVIDIA RTX 显卡和兼容的驱动。' },
  ];

  return (
    <>
    <GlassDialog className="settings-dialog" open={open} onOpenChange={onOpenChange} radius={28}
      title="启动器设置" description="启动选项会自动保存，下次启动游戏时生效。" closeLabel="关闭设置">
      <GroupBox className="settings-section" title="输入模式" radius={18} padding={0}>
        <div className="input-settings">
          <GlassSegmentedControl aria-label="输入模式" value={state.keyboard ? 'mnk' : 'pad'} disabled={state.busy}
            items={[{ value: 'pad', label: '手柄模式' }, { value: 'mnk', label: '键盘模式' }]}
            onValueChange={mode => send('input-mode', mode)} />
          {state.keyboard && <GlassButton id="key-bindings-button" variant="gray" disabled={state.busy}
            aria-haspopup="dialog" onClick={openKeys}>自定义键位</GlassButton>}
        </div>
      </GroupBox>
      <GroupBox className="settings-section" title="游戏启动" radius={18} padding={0}>
        {rows.map(item => (
          <div className="setting-row" key={item.key}>
            <div className="setting-copy">
              <Text variant="subhead" emphasized>{item.label}</Text>
              {item.detail && <Text variant="footnote" tone="secondary" id={`setting-${item.key}-detail`}>{item.detail}</Text>}
            </div>
            <GlassSwitch aria-label={item.label} aria-describedby={item.detail ? `setting-${item.key}-detail` : undefined}
              name={item.key} checked={state[item.key]} disabled={item.disabled}
              onCheckedChange={value => send('setting', item.key, value)} />
          </div>
        ))}
      </GroupBox>
      <GroupBox className="settings-section" title="运行组件" radius={18} padding={0}>
        <div className="runtime-tools">
          <GlassButton variant="gray" icon={<Icon name="download" />} disabled={state.checkingUpdates}
            onClick={() => send('check-updates')}>{state.checkingUpdates ? '正在检测更新…' : '检测更新'}</GlassButton>
          {state.launcherUpdate && <GlassButton variant="gray" icon={<Icon name="download" />} disabled={state.busy || state.gameRunning}
            onClick={() => send('install-launcher-update')}>更新启动器 {state.launcherUpdate}</GlassButton>}
        </div>
        {state.updateCheckStatus && <Text as="p" className="runtime-feedback" variant="footnote"
          tone="secondary" role="status">{state.updateCheckStatus}</Text>}
        <div className="runtime-tools">
          <GlassButton variant="gray" icon={<Icon name="download" />} disabled={state.busy || !(state.needsRuntime || state.runtimeUpdate)}
            onClick={() => send('download')}>{state.needsRuntime ? '下载 Larp 组件' : state.runtimeUpdate ? '更新 Larp ' + state.latestRuntime : 'Larp 已就绪'}</GlassButton>
          <GlassButton variant="gray" icon={<Icon name="download" />} disabled={state.busy}
            onClick={() => send('neural-download')}>{state.neuralReady ? '检查 DLSS 5 组件' :
              state.neuralRepair ? '修复 DLSS 5 组件' : '下载并安装 DLSS 5'}</GlassButton>
        </div>
        {showInstallation ? <InstallationFeedback state={state} /> :
          (state.busy || state.statusTone === 'error' || state.status?.includes('实验组件已就绪')) && <Text as="p" className="runtime-feedback" variant="footnote"
            tone={state.statusTone === 'error' ? 'destructive' : 'secondary'} role="status">{state.status}</Text>}
        <div className="runtime-tools runtime-advanced">
          {state.neuralAddons && <GlassButton variant="gray" icon={<Icon name="folder" />} disabled={state.busy}
            onClick={() => send('neural-library')}>选择 NVIDIA 运行库</GlassButton>}
          <GlassButton variant="gray" icon={<Icon name="folder" />} disabled={state.busy}
            onClick={() => send('neural-folder')}>选择已安装组件</GlassButton>
          <GlassButton variant="gray" icon={<Icon name="download" />} disabled={state.busy || !(state.needsRuntime || state.runtimeUpdate)}
            onClick={() => { onOpenChange(false); send('import'); }}>导入 Larp ZIP</GlassButton>
          <GlassButton variant="gray" icon={<Icon name="external" />} onClick={() => send('release')}>项目发布页</GlassButton>
        </div>
      </GroupBox>
      <StorageSettings state={state} requestCleanup={() => setConfirmCleanup(true)} />
      <div className="settings-footer">
        <Text variant="footnote" tone={state.preferencesSaveError ? 'destructive' : 'secondary'} role="status">
          {state.preferencesSaveError ? '保存失败。' + state.preferencesSaveError : state.savedPreferences ? '设置已保存' : ''}
        </Text>
        <GlassButton variant="glassProminent" onClick={() => onOpenChange(false)}>完成</GlassButton>
      </div>
    </GlassDialog>
    {open && confirmCleanup && storage && <GlassAlert open title="清理旧驱动缓存？"
      message={`将移除 ${storage.oldCount} 个旧驱动的管线缓存目录，共 ${formatBytes(storage.oldCache)}。`}
      onOpenChange={next => { if (!next) setConfirmCleanup(false); }}
      actions={[
        { key: 'cancel', label: '取消', role: 'cancel' },
        { key: 'clean', label: '清理', role: 'destructive', onSelect: () => send('clean-old-pipelines') },
      ]} />}
    </>
  );
}

createRoot(document.getElementById('root')!).render(<Launcher />);
