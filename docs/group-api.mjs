import { mkdir, readFile, readdir, unlink, writeFile } from 'node:fs/promises';

const docs = new URL('./', import.meta.url);
const api = new URL('api/', docs);
const siteApi = new URL('_site/api/', docs);
const manual = new URL('reference/', docs);
const screenshots = new Set(await readdir(new URL('assets/editor/', docs)));
const workspaceScreenshots = new Map([
  ['EnhancedInputDock', 'workspace-mappings.png'],
  ['SequenceWorkspace', 'workspace-graph.png'],
  ['DeviceVisualizer', 'workspace-devices.png'],
  ['CalibrationWizard', 'workspace-calibration.png'],
  ['InputProfilerView', 'workspace-profiler.png'],
  ['InputScopeView', 'workspace-live-input.png'],
  ['RecordingPlayback', 'workspace-recordings.png'],
]);

// The group order is also the fallback order for types without a dedicated manual page.
const groups = new Map([
  ['runtime', 'Host, users and routing'],
  ['actions', 'Actions, bindings and configuration'],
  ['events', 'Events, signals and lifecycle'],
  ['modifiers', 'Modifiers'],
  ['triggers', 'Triggers'],
  ['conditions', 'Conditions'],
  ['sequences', 'Sequence nodes and macros'],
  ['nodes', 'Scene nodes and controls'],
  ['devices', 'Sources, devices and haptics'],
  ['values', 'Values and samples'],
  ['customization', 'Rebinding, profiles and prompts'],
  ['tools', 'Diagnostics and editor tools'],
]);

const categories = [
  ['runtime', /^(EnhancedInput|DeviceFilter|InputUserView|StackEntryInfo)$/],
  ['nodes', /^InputUserNodeRoute$/],
  ['devices', /^(InputUserHaptics|InputUserSensors|IAdaptiveTriggerOutput|TriggerResistance(?:Mode)?|TriggerSide|CompoundLayout|DeviceView|MotionSensor|ValueNature)$/],
  ['tools', /^(ApiTier|ApiTierAttribute|ApiTiers|BindingTraceStatus|CalibrationResult|CalibrationStage|CalibrationTarget|CapturedSample|DeviceReportEntry|EventArrivalStats|IssueRules|Profiled\w+|ProfilerSample|ScopeValues)$/],
  ['modifiers', /^BranchCondition$/],
  ['triggers', /^ConditionCheck$/],
  ['actions', /^ValueAccumulation$/],
  ['conditions', /^(ActionStatus|ValueComparison)$/],
  ['events', /EventHandler$|^InputProvenance$/],
  ['actions', /^(AnalogSampling|BindingOwnership|BindingAddress|ExplicitOwner(?:Kind)?|EnhancedInputHints|InputUserOwnership)$/],
  ['values', /^(ContactPhase|ContactSelection|InputEnumOption|EnumSelection|InputJoint|IntegerRounding|InvalidOption|ReadStatus)$/],
  ['conditions', /^TimeMeasure$/],
  ['modifiers', /^(LatchMode|RelativeTo|GyroAimSpace)$/],
  ['triggers', /^(CrossingDirection|VelocityMeasure|MissedPulses)$/],
  ['sequences', /^(PressMoment|TurnSense|RecordedPress)$/],
  ['runtime', /^(JoinMode|RawInputState|RawKind|ReconnectPolicy|InjectionHandle|VirtualControlHandle|InputTester)$/],
  ['devices', /^(DeviceProfile|Controller.*|CompoundSlot|GestureChannel|IEyeTracker|InputControl.*|KeyMatch|MouseGazeSimulator|OpposingInputs|PenChannel|TouchChannel|TouchpadChannel)$/],
  ['tools', /^(CaptureChannel|CaptureKind|ControlStatistics|GapStatistics|HelpAttribute|IRawInputObserver|IssueSeverity|PlotGroup|StickAnalyzer|UserReportEntry)$/],
  ['events', /Event|EndReason|TriggerPhase|InputEdges|ActionSubscription/],
  ['modifiers', /Modifier|^(Acceleration|Branch|Calibration|Combine|Curve|Deadzone|Normalize|PointerSpace|Quantize|Rotation|Smoothing|Swizzle|ViewRelative|WorldPlane)/],
  ['triggers', /Trigger|^(Pulse|Tap|Threshold)/],
  ['conditions', /Condition|Rule/],
  ['sequences', /Sequence|NodeRun|NodeResult|MotionKind|RotationSense|StepSource|StepMoment/],
  ['nodes', /Node$|Adapter$|^(Virtual|TouchLayout|TouchControl|TouchZone)/],
  ['runtime', /^(EnhancedInput$|InputUser|InputRoute|UserRef|InputJoin|InputScope|InputFrame|InputLoop|TickMode|IntakeStage|GuiPolicy|ContextHandle|ContextOptions|DeviceFilter)/],
  ['values', /Value|Sample|Snapshot|Tracking|Skeleton|Pose|InputRay|Payload|ActionState|TouchContact/],
  ['customization', /Rebind|CaptureOptions|Profile|Preset|Prompt|Glyph|InputControlScheme|Layout|Accessibility|Conflict/],
  ['devices', /Device|Backend|Joy|Midi|XR|Haptic|Sensor|Source|Composite|ForceFeedback/],
  ['tools', /Diagnostic|Calibration|Visualizer|Record|Profiler|Profiled|Monitor|Overlay|InputCapture|OutputTester|HistoryPlot|CurveView|HelpBar|BindingIssue|BindingValidator/],
  ['actions', /Action|Binding|Mapping|Config|InputMap|InputResource|InputCodeGenerator/],
];

const manualTypes = new Map();
for (const directory of await readdir(manual, { withFileTypes: true })) {
  if (!directory.isDirectory() || !groups.has(directory.name)) continue;
  for (const file of await readdir(new URL(`${directory.name}/`, manual))) {
    if (!/^[A-Z][A-Za-z0-9]*(?:\.[A-Za-z0-9]+)*\.md$/.test(file)) continue;
    manualTypes.set(file.slice(0, -3), { category: directory.name, file });
  }
}

const tocUrl = new URL('toc.yml', api);
const generated = await readFile(tocUrl, 'utf8');
const types = new Map();
// Read type entries from the DocFX TOC. Re-running the grouping step is safe.
for (const match of generated.matchAll(/^\s*- uid: (GodotEnhancedInput\.[^\r\n]+)\r?\n\s+name: ([^\r\n]+)\r?\n\s+type: (\w+)/gm)) {
  types.set(match[1], { uid: match[1], name: match[2], kind: match[3] });
}
if (types.size === 0) throw new Error('No API types found. Run DocFX metadata first.');

for (const [name, { category, file }] of manualTypes) {
  if (!types.has(`GodotEnhancedInput.${name}`)) {
    throw new Error(`Manual page reference/${category}/${file} has no type in the current API metadata.`);
  }
}

// Metadata can leave YAML from a previous assembly in its destination. DocFX
// would publish those files even though they are absent from the current TOC.
const metadata = JSON.parse(await readFile(new URL('.manifest', api), 'utf8'));
const metadataFiles = new Set(Object.values(metadata));
const typePages = new Set([...metadataFiles].map(file => file.replace(/\.yml$/, '.html')));
await pruneRetiredFiles(api, /^GodotEnhancedInput(?:\.[\w]+)*\.yml$/, metadataFiles);
await pruneRetiredFiles(siteApi, /^GodotEnhancedInput(?:\.[\w]+)*\.html$/, typePages);

async function pruneRetiredFiles(directory, pattern, current) {
  let files;
  try {
    files = await readdir(directory, { withFileTypes: true });
  } catch (error) {
    if (error.code !== 'ENOENT') throw error;
    return;
  }
  for (const file of files) {
    if (file.isFile() && pattern.test(file.name) && !current.has(file.name)) {
      await unlink(new URL(file.name, directory));
    }
  }
}

const entries = new Map([...groups.keys()].map(key => [key, []]));
const overwrites = [];
for (const type of types.values()) {
  const name = type.uid.slice('GodotEnhancedInput.'.length);
  const documented = manualTypes.get(name);
  const category = name === 'EnhancedInput' ? 'runtime'
    : documented?.category ?? categories.find(([, pattern]) => pattern.test(name))?.[0];
  if (!category) throw new Error(`Assign ${type.uid} to a reference category.`);
  entries.get(category).push(type);
  if (documented && name !== 'EnhancedInput') {
    const image = workspaceScreenshots.get(name) ?? `${name}.png`;
    const figure = screenshots.has(image)
      ? `\n![Godot editor view for ${name}](../assets/editor/${image})\n`
      : '';
    overwrites.push(`---\nuid: ${type.uid}\n---\n\n[Read the ${name} manual page](../reference/${documented.category}/${documented.file}).\n${figure}`);
  }
}

const toc = ['### YamlMime:TableOfContent', 'items:'];
const categoryPages = new URL('categories/', api);
const categoryLinks = [];
await mkdir(categoryPages, { recursive: true });
for (const [category, title] of groups) {
  const children = entries.get(category);
  if (children.length === 0) continue;
  toc.push(`- name: ${JSON.stringify(title)}`, `  href: categories/${category}.md`, '  items:');
  categoryLinks.push(`- [${title}](categories/${category}.md)`);
  for (const { uid, name, kind } of children) toc.push(`  - uid: ${uid}`, `    name: ${name}`, `    type: ${kind}`);

  const rows = children.map(({ uid, kind }) => `| [${uid.slice('GodotEnhancedInput.'.length)}](xref:${uid}) | ${kind} |`);
  const page = [
    `# ${title} API`, '',
    `[Feature manual](../../reference/${category}/index.md)`, '',
    '| Type | Kind |', '|---|---|', ...rows, '',
  ];
  await writeFile(new URL(`${category}.md`, categoryPages), page.join('\n'));
}
overwrites.unshift([
  '---', 'uid: GodotEnhancedInput', '---', '',
  'Browse this build’s API by feature. Each category lists the types available in the current assembly.', '',
  ...categoryLinks, '',
  '[Open the feature manual](../reference/index.md).', '',
].join('\n'));
await writeFile(tocUrl, toc.join('\n') + '\n');
await writeFile(new URL('manual-links.md', api), overwrites.join('\n'));
console.log(`Grouped ${types.size} API types into ${categoryLinks.length} categories and linked ${overwrites.length - 1} manual pages.`);
