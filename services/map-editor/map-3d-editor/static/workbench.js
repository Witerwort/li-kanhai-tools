/* Workbench controls share a single document with the native WebGL view. */
let workbenchMode = 'inspect';
let brushKind = 'terrain';
let spacePan = false;
let rampStart = null;
let wallEditing = false;
let pairStart = null;
let pairEditing = false;
let cameraProjection = null;
let workbenchChecks = {blocks:[],warnings:[],regionLinks:{},stats:{}};
let checkTimer;
let checkVersion = 0;
let activeDraft = null;
let unsavedProject = false;
let autosaveTimer;
let previewDecision;
let treeAnchor = null;
let currentProfile = null;
let ownerRequest = 0;
const initialOwners = new Map();
const forceCache = new Map();
const foldedCircles = new Set();
const pinyinCollator = new Intl.Collator('zh-CN-u-co-pinyin');
const initials = [...'abcdefghjklmnopqrstwxyz'];
const firstPinyin = [...'阿八擦搭蛾发噶哈击喀垃妈拿哦啪期然撒塌挖昔压匝'];

function searchInitials(name) {
  return Array.from(name, character => {
    if (!/\p{Script=Han}/u.test(character)) return character.toLowerCase();
    let index = firstPinyin.length - 1;
    while (index > 0 && pinyinCollator.compare(character, firstPinyin[index]) < 0) index--;
    return initials[index];
  }).join('');
}

function matchesSite(row, key) {
  if (!key) return true;
  return row.name.toLowerCase().includes(key) || String(row.id) === key ||
    (cityNameById.get(row.city) ?? '').includes(key) || searchInitials(row.name).startsWith(key);
}

function installWorkbenchTemplates() {
  $('layerPanel').append($('layerTemplate').content.cloneNode(true));
  $('toolsPanel').append($('advancedTemplate').content.cloneNode(true));
  for (const id of ['territoryMode', 'territoryFill']) {
    const input = $(id);
    const label = document.querySelector('label[for="' + id + '"]');
    if (label) $('layerPanel').prepend(label, input);
    else $('layerPanel').prepend(input.closest('label') ?? input);
  }
}

const brushModes = {
  terrain:[['terrain','地形与贴图'],['terrain-fill','地形油漆桶'],['material','仅刷地表材质']],
  raise:[['raise','抬高'],['lower','降低'],['smooth','平滑'],['flatten','整平'],['ramp','坡道']],
  area:[['area','府域画笔'],['area-fill','府域油漆桶'],['box','屏幕框选'],['lasso','多边形圈选']]
};

function selectPanel(name) {
  for (const panel of document.querySelectorAll('[data-page]')) panel.hidden = panel.dataset.page !== name;
  for (const button of document.querySelectorAll('[data-panel]')) {
    button.classList.toggle('active', button.dataset.panel === name);
    button.setAttribute('aria-pressed', String(button.dataset.panel === name));
  }
  if (name === 'checks') queueChecks(0);
  if (name === 'profiles') void refreshProjectLists();
}

function selectMode(mode) {
  cancelBrush();
  workbenchMode = mode;
  rampStart = null;
  wallEditing = pairEditing = false;
  pairStart = null;
  $('wallTool').classList.remove('active');
  $('pairTool').classList.remove('active');
  $('siteSettings').hidden = mode !== 'site';
  for (const button of document.querySelectorAll('.tool-modes button[data-mode]')) {
    button.classList.toggle('active', button.dataset.mode === mode);
    button.setAttribute('aria-pressed', String(button.dataset.mode === mode));
  }
  if (!['terrain','area'].includes(mode) && selectedCells.size) {
    selectedCells.clear();
    updateBatch();
  }
  const tools = brushModes[mode] || [];
  $('brushTool').replaceChildren(...tools.map(([key,label]) => new Option(label,key)));
  setBrushKind(tools[0]?.[0] ?? mode);
  selectPanel('tools');
}

function setBrushKind(tool) {
  brushKind = tool;
  state.mode = ['box','lasso','area-fill'].includes(tool) ? 'area' : tool === 'terrain-fill' ? 'terrain' : tool;
  rampStart = null;
  document.body.dataset.mode = state.mode;
  $('brushCursor').style.display = 'none';
  const fill = tool.endsWith('-fill');
  $('fillLimit').hidden = $('fillAmountLabel').hidden = !fill;
  $('flattenSettings').hidden = tool !== 'flatten';
  $('boxAreas').checked = tool === 'box' || tool === 'lasso';
  if ($('boxAreas').checked) $('batchMode').checked = true;
  $('batchMode').closest('label').hidden = fill || $('boxAreas').checked;
  $('modeHint').textContent = ({
    'terrain-fill':'点选同地形的连通区域', 'area-fill':'点选同归属的连通陆地',
    box:'拖动框选 · Shift 加选 · Ctrl 减选', lasso:'拖动圈选 · Shift 加选 · Ctrl 减选',
    flatten:'整平 · Alt 吸取高度', ramp:'先选坡道起点，再选终点'
  })[tool] ?? modeHints[state.mode];
  if (state.mode === 'area' && $('territoryMode').value === '0') $('territoryMode').value = '1';
  draw();
}

function setHistory(history) {
  if (!history) return;
  for (const [key,id,shortcut] of [['undo','historyUndo','Ctrl+Z'],['redo','historyRedo','Ctrl+Y']]) {
    const button = $(id), tool = key === 'undo' ? '撤销' : '重做';
    button.disabled = !history[key];
    button.title = history[key] ? `${tool}：${history[key]}（${shortcut}）` : `${tool}（${shortcut}）`;
  }
}

async function travelHistory(action) {
  if (!mesh || editing || pointer || previewDecision || $(action === 'undo' ? 'historyUndo' : 'historyRedo').disabled) return;
  editing = true;
  try {
    applyLayout(await api('/api/history',{action}));
    if (state.selected) await choose(...state.selected);
    log(action === 'undo' ? '已撤销一步' : '已重做一步');
  } catch (error) {
    log(error.message,true);
  } finally {
    editing = false;
  }
}

function updateDirty(dirty) {
  unsavedProject = dirty;
  $('dirtyPill').hidden = !dirty;
  const label = activeDraft ? `工程 ${activeDraft}` : currentProfile ? `方案 ${currentProfile}` : '原版地图';
  $('projectPill').textContent = state.legacyAlignment ? `${label} · 旧版对齐` : label;
}

function projectSettings() {
  const scenarios = [...$('scenarioList').querySelectorAll('input:checked')].map(input => Number(input.value));
  return {alignment:[state.shiftX,state.shiftY], scenarios};
}

function noteWorkbenchEdit() {
  updateDirty(true);
  queueChecks();
  clearTimeout(autosaveTimer);
  autosaveTimer = setTimeout(() => {
    if (editing) { noteWorkbenchEdit(); return; }
    const name = activeDraft || undefined;
    api('/api/draft',{action:'autosave',name,...projectSettings()})
      .catch(error => log(`自动恢复点写入失败：${error.message}`,true));
  }, 800);
}

function previewWorkbench(title, details) {
  if (previewDecision) return Promise.resolve(false);
  $('previewTitle').textContent = title;
  $('previewDetails').textContent = details;
  $('mapPreview').hidden = false;
  return new Promise(resolve => { previewDecision = resolve; $('previewApply').focus(); });
}

function finishPreview(apply) {
  if (!previewDecision) return;
  const resolve = previewDecision;
  previewDecision = null;
  $('mapPreview').hidden = true;
  resolve(apply);
}

function searchMap() {
  if (!mesh) return;
  const value = $('mapSearch').value.trim().toLowerCase();
  if (!value) return;
  const coords = /^(\d{1,3})\s*[,，]\s*(\d{1,3})$/.exec(value);
  if (coords) {
    const point = [Number(coords[1]), Number(coords[2])];
    if (point.some(coordinate => coordinate > 219)) { log('坐标范围为 0–219',true); return; }
    jump(...point);
    return;
  }
  const site = data.regions.find(row => row.name === value || String(row.id) === value) ??
    data.regions.find(row => matchesSite(row,value));
  if (site) selectTreeSite(site,true);
  else log(`未找到据点「${value}」`,true);
}

function selectTreeSite(site, locate, event) {
  if (event?.shiftKey && treeAnchor !== null) {
    const visible = [...$('treeRows').querySelectorAll('.tree-site')].map(button => Number(button.dataset.site));
    const a = visible.indexOf(treeAnchor), b = visible.indexOf(site.id);
    if (a >= 0 && b >= 0) visible.slice(Math.min(a,b),Math.max(a,b)+1).forEach(id => chosenSiteIds.add(id));
    else chosenSiteIds.add(site.id);
  } else if (event?.ctrlKey) {
    if (chosenSiteIds.has(site.id)) chosenSiteIds.delete(site.id);
    else chosenSiteIds.add(site.id);
  } else {
    chosenSiteIds.clear();
    chosenSiteIds.add(site.id);
  }
  treeAnchor = site.id;
  $('siteChoice').value = site.id;
  if(locate) jump(...site.center);
  else void choose(...site.center);
  refreshSiteBatch();
  markTreeSelection();
}

function markTreeSelection(siteId) {
  for (const button of $('treeRows').querySelectorAll('.tree-site')) {
    const id=Number(button.dataset.site);
    button.setAttribute('aria-selected',String(chosenSiteIds.has(id)||id===siteId));
    if(id===siteId){
      button.closest('details').open=true;
      button.scrollIntoView({block:'nearest',inline:'nearest'});
    }
  }
}

function showTreeMenu(site, event) {
  const menu = $('treeMenu');
  menu.replaceChildren();
  selectTreeSite(site, false, event);
  const actions = [
    ['定位据点', () => selectTreeSite(site, true)],
    ['改名', () => { selectMode('site'); $('renameSiteValue').focus(); }],
    ['改挂都市圈', () => { selectMode('site'); $('deleteCity').focus(); }],
    ['预览重划', () => { selectMode('site'); $('batchPartition').click(); }],
    ['预览删除', () => { selectMode('site'); $('deleteSite').click(); }]
  ];
  for (const [label, action] of site.kind === 18 ? actions.slice(0,1) : actions) {
    const button = document.createElement('button');
    button.textContent = label;
    button.onclick = () => { menu.hidden = true; action(); };
    menu.append(button);
  }
  menu.hidden = false;
  menu.style.left = `${Math.min(event.clientX, innerWidth-menu.offsetWidth-5)}px`;
  menu.style.top = `${Math.min(event.clientY, innerHeight-menu.offsetHeight-5)}px`;
}

function renderMapTree() {
  if (!data?.regions) return;
  const list = $('treeRows'), previousScroll = list.scrollTop;
  const key = $('treeFilter').value.trim().toLowerCase(), filter = $('treeScope').value;
  const modified = new Set(state.changedSites ?? []);
  for (const edit of state.edits.values()) {
    modified.add(Number(edit.area ?? data.area[edit.y]?.[edit.x]));
    modified.add(Number(data.area[edit.y]?.[edit.x]));
  }
  const issues = new Set([...workbenchChecks.blocks,...workbenchChecks.warnings].map(item => item.region));
  const groups = new Map();
  let total = 0;
  for (const row of data.regions) {
    if (!matchesSite(row,key) || (filter === 'issues' && !issues.has(row.id)) || (filter === 'changed' && !modified.has(row.id))) continue;
    if (!groups.has(row.city)) groups.set(row.city, []);
    groups.get(row.city).push(row);
    total++;
  }
  const fragment = document.createDocumentFragment();
  for (const [city, rows] of [...groups].sort(([a],[b]) => a-b)) {
    const group = document.createElement('details'), title = document.createElement('summary');
    const count = data.regions.filter(row => row.city === city && row.kind === 15).length;
    group.className = 'tree-group';
    group.open = Boolean(key) || !foldedCircles.has(city);
    group.ontoggle = () => { if (!key) group.open ? foldedCircles.delete(city) : foldedCircles.add(city); };
    title.textContent = `${cityNameById.get(city) ?? city}都市圈 · ${count} 府`;
    group.append(title);
    for (const row of rows.sort((a,b) => (a.kind===16?-1:a.kind===15?1:0) - (b.kind===16?-1:b.kind===15?1:0) || a.id-b.id)) {
      const button = document.createElement('button'), name = document.createElement('span'), meta = document.createElement('span');
      const links = row.kind === 16 ? data.cityLinks?.[row.city] : workbenchChecks.regionLinks[row.id];
      const tiles = workbenchChecks.stats[row.id]?.tiles;
      button.className = 'tree-site';
      button.dataset.site = row.id;
      const selected=state.selected?.[0]===row.center[0]&&state.selected?.[1]===row.center[1];
      button.setAttribute('aria-selected',String(chosenSiteIds.has(row.id)||selected));
      name.textContent = `${terrainNames[row.kind]} · ${row.name}`;
      meta.textContent = [tiles != null && row.kind===15 ? `${tiles} 格` : '',links ? `邻 ${links.length}` : '',issues.has(row.id) ? '●' : ''].filter(Boolean).join(' · ');
      meta.className = `tree-meta${issues.has(row.id)?' issue':''}`;
      button.append(name,meta);
      button.onclick = event => selectTreeSite(row,false,event);
      button.ondblclick = event => selectTreeSite(row,true,event);
      button.oncontextmenu = event => { event.preventDefault(); showTreeMenu(row,event); };
      group.append(button);
    }
    fragment.append(group);
  }
  list.replaceChildren(fragment);
  list.scrollTop = previousScroll;
  $('treeTotal').textContent = `${total} 处`;
}

function updateSiteTools() {
  const site = currentSite();
  const valid = site && site.kind !== 18;
  $('renameSiteValue').disabled = $('renameSite').disabled = !valid;
  $('moveSite').disabled = $('deleteSite').disabled = !valid;
  const max = site?.kind === 15 ? 17 : 3;
  $('renameSiteValue').maxLength = max;
  $('renameSiteValue').value = site?.name ?? '';
  $('renameLimit').textContent = site ? `余 ${Math.max(0, max - site.name.length)} 字` : '';
  $('wallTool').hidden = site?.kind !== 17;
  if (site?.kind === 16) {
    const circle = data.regions.filter(row => row.city === site.city);
    const land = circle.reduce((sum,row) => sum + (workbenchChecks.stats[row.id]?.land ?? 0),0);
    const income = circle.reduce((sums,row) => sums.map((sum,index) => sum + row.income[index]),[0,0,0]);
    $('citySummary').textContent = `${circle.filter(row=>row.kind===15).length} 府 · ${land} 陆格 · 金钱 ${income[0]} · 粮食 ${income[1]} · 募兵 ${income[2]}`;
  } else $('citySummary').textContent = '';
}

function queueChecks(delay=250) {
  if (!mesh) return;
  const request = ++checkVersion;
  clearTimeout(checkTimer);
  checkTimer = setTimeout(async () => {
    try {
      const result = await api('/api/checks');
      if (request !== checkVersion) return;
      workbenchChecks = result;
      let mismatches = 0, firstMismatch;
      const level = waterHeight();
      for (let y=0; y<220; y++) for (let x=0; x<220; x++) {
        const terrain = terrainAt(x,y);
        if (!terrain || [15,16,17,18,22,23].includes(terrain)) continue;
        const p = center(x,y);
        if (p.some(axis=>axis<0||axis>2048)) continue;
        if ([12,13,14,21,24].includes(terrain) === (heightAt(...p) > level)) {
          mismatches++;
          firstMismatch ??= [x,y];
        }
      }
      if (mismatches) result.warnings.push({code:'water',point:firstMismatch,label:`${mismatches} 格水陆高度不一致`});
      if (fieldScene) {
        const leftovers={plants:{count:0},props:{count:0}};
        for (const group of fieldScene.groups) {
          if (!(group.type in leftovers) ||
              (group.type==='props' && !fieldScene.rockMeshes.has(group.ordinal))) continue;
          for (const row of group.rows) {
            const point=nearestTile(row[0]/100,row[group.type==='props'?2:1]/100);
            if(!point)continue;
            const [x,y]=point,changed=cellEdit(x,y)?.terrain;
            if(changed==null||data.terrain[y][x]===changed)continue;
            const conflict=group.type==='plants'?[1,2,12,13,14,21,22,23,24].includes(changed):![8,9,10,11,19,20].includes(changed);
            if(!conflict)continue;
            leftovers[group.type].point??=point;
            leftovers[group.type].count++;
          }
        }
        for (const [type,item] of Object.entries(leftovers)) if(item.count) {
          const label=type==='plants'?'植被':'山石';
          result.warnings.push({code:type,point:item.point,label:`${item.count} 项${label}与已改地形重叠`});
        }
      }
      const list = $('checkList');
      list.replaceChildren();
      for (const [heading,items,style] of [['阻塞项',result.blocks,'danger'],['警告项',result.warnings,'']]) {
        const title = document.createElement('h3');
        title.textContent = `${heading} · ${items.length}`;
        title.className = style;
        list.append(title);
        for (const item of items) {
          const button = document.createElement('button');
          button.className = `wide check-item ${style}`;
          button.textContent = item.label;
          button.disabled = !item.point;
          button.onclick = () => jump(...item.point);
          list.append(button);
        }
      }
      for (const id of ['exportBtn','saveGame','saveProfile']) $(id).disabled = !!result.blocks.length;
      renderMapTree();
      updateSiteTools();
      draw();
    } catch (error) {
      if (request === checkVersion) log(`全图检查失败：${error.message}`,true);
    }
  }, delay);
}

function drawWorkbenchLayers(projection, view) {
  cameraProjection = {projection,view};
  const selected = new Set(chosenSiteIds);
  if (state.selected) selected.add(areaAt(...state.selected));
  const cities = new Map(citySites.map(city => [city.city,city]));
  const append = (rows, a, b) => {
    for (const site of [a,b]) {
      const [x,z] = center(...site.center);
      rows.push(x,heightAt(x,z)+4,z);
    }
  };
  if ($('cityLines').checked) {
    const base = [], highlight = [], seen = new Set();
    for (const [id, peers] of Object.entries(data.cityLinks ?? {})) {
      for (const peer of peers) {
        const a = cities.get(Number(id)), b = cities.get(peer);
        if (!a || !b) continue;
        const key = [a.id,b.id].sort((x,y)=>x-y).join(',');
        if (seen.has(key)) continue;
        seen.add(key);
        append(selected.has(a.id)||selected.has(b.id)?highlight:base,a,b);
      }
    }
    if (base.length) drawLineArray(new Float32Array(base),projection,view,[.94,.72,.37,.75],gl.LINES);
    if (highlight.length) drawLineArray(new Float32Array(highlight),projection,view,[1,.92,.62,1],gl.LINES);
  }
  if ($('regionLines').checked) {
    const base = [], alert = [], seen = new Set();
    for (const [id, peers] of Object.entries(workbenchChecks.regionLinks)) for (const peer of peers) {
      const a = regionById.get(Number(id)), b = regionById.get(peer);
      if (!a || !b) continue;
      const key = [a.id,b.id].sort((x,y)=>x-y).join(',');
      if (seen.has(key)) continue;
      seen.add(key);
      append(peers.length>8 || workbenchChecks.regionLinks[peer]?.length>8 ? alert:base,a,b);
    }
    if (base.length) drawLineArray(new Float32Array(base),projection,view,[.27,.83,.77,.65],gl.LINES);
    if (alert.length) drawLineArray(new Float32Array(alert),projection,view,[1,.27,.21,1],gl.LINES);
  }
}

function pointInPolygon(x,y,polygon) {
  let inside = false;
  for (let i=0,j=polygon.length-1;i<polygon.length;j=i++) {
    const [ax,ay]=polygon[i], [bx,by]=polygon[j];
    if ((ay>y)!==(by>y) && x<(bx-ax)*(y-ay)/(by-ay)+ax) inside = !inside;
  }
  return inside;
}

function pickScreenArea(points, modifiers) {
  if (!cameraProjection) return;
  const {projection,view}=cameraProjection, rect=canvas.getBoundingClientRect();
  if (!modifiers.shiftKey && !modifiers.ctrlKey) selectedCells.clear();
  const xs = points.map(point=>point[0]), ys=points.map(point=>point[1]);
  const limits=[Math.min(...xs),Math.max(...xs),Math.min(...ys),Math.max(...ys)];
  for (let y=0;y<220;y++) for (let x=0;x<220;x++) {
    const [px,pz]=center(x,y), py=heightAt(px,pz);
    const vx=view[0]*px+view[4]*py+view[8]*pz+view[12];
    const vy=view[1]*px+view[5]*py+view[9]*pz+view[13];
    const vz=view[2]*px+view[6]*py+view[10]*pz+view[14];
    if (vz>=-.5) continue;
    const sx=rect.left+(1+projection[0]*vx/-vz)*rect.width/2;
    const sy=rect.top+(1-projection[5]*vy/-vz)*rect.height/2;
    if(sx<limits[0]||sx>limits[1]||sy<limits[2]||sy>limits[3]) continue;
    if(pointInPolygon(sx,sy,points)) {
      const cell=`${x},${y}`;
      modifiers.ctrlKey ? selectedCells.delete(cell) : selectedCells.add(cell);
    }
  }
  updateBatch();
}

function sampleWorkbench(point, tile) {
  const [x,y] = tile;
  const edit = cellEdit(x,y);
  if (state.mode === 'terrain') {
    const value = terrainAt(x,y);
    if (colorMap[value]) $('terrain').value = value;
  } else if (state.mode === 'material') {
    const value = materialAtPointer(point,edit);
    if (value != null) $('nativeMaterial').value = value;
    if (edit?.material in colorMap) $('terrain').value = edit.material;
  } else if (state.mode === 'area') {
    $('area').value = areaAt(x,y);
  } else if (brushModes.raise.some(([mode]) => mode===state.mode)) {
    $('flattenMode').value='fixed';
    $('targetHeight').value=Math.round(heightAt(...point)/VERTICAL_SCALE);
    if (state.mode !== 'flatten' && state.mode !== 'ramp') {
      $('brushTool').value='flatten';
      setBrushKind('flatten');
    }
  }
  void choose(x,y);
  log(`已吸取 (${x}, ${y})`);
}

function materialAtPointer(point, edit) {
  if(!nativeGround)return undefined;
  const x=Math.max(0,Math.min(H-1,Math.round(point[0])));
  const z=Math.max(0,Math.min(H-1,Math.round(point[1])));
  return (edit&&nativeGround.paletteIndex(edit))??nativeGround.originalControl[(z*H+x)*3];
}

let hoverFrame = null;
let hoverPosition = null;
function clearHover() {
  if(hoverFrame!==null)cancelAnimationFrame(hoverFrame);
  hoverFrame=null;
  hoverPosition=null;
  $('hoverInfo').textContent='';
}
function reportHover(event) {
  if (!mesh || pointer) return;
  hoverPosition=[event.clientX,event.clientY];
  if(hoverFrame!==null)return;
  hoverFrame = requestAnimationFrame(() => {
    hoverFrame = null;
    if (pointer || editing || !hoverPosition) return;
    const point=pickPoint(...hoverPosition), tile=point && nearestTile(...point);
    if (!tile) { $('hoverInfo').textContent=''; return; }
    const area=regionById.get(areaAt(...tile)), edit=cellEdit(...tile), terrain=terrainAt(...tile);
    const palette=materialAtPointer(point,edit);
    const label=nativeGround?.materialLabels[palette] ?? terrainNames[edit?.material ?? terrain];
    $('hoverInfo').textContent=`(${tile.join(', ')}) ${terrainNames[terrain] ?? '—'} · 高 ${Math.round(heightAt(...point)/VERTICAL_SCALE)} · ${label || '原版地表'} · ${area?.name ?? '无府域'} ${cityNameById.get(area?.city) ?? ''}`;
  });
}

async function pickRamp(point, tile) {
  const endpoint = {point,tile,height:heightAt(...point)/VERTICAL_SCALE};
  if (!rampStart) {
    rampStart=endpoint;
    $('modeHint').textContent=`起点 (${tile.join(', ')}) · 请选择终点`;
    return;
  }
  if (rampStart.tile.every((coordinate,index)=>coordinate===tile[index])) {
    log('坡道起终点必须不同。',true);
    return;
  }
  const start=rampStart;
  const params={radius:+$('heightRadius').value,amount:Math.min(1,+$('heightAmount').value/100),
    operation:'ramp',startHeight:start.height,endHeight:endpoint.height};
  const length=Math.hypot(...point.map((value,index)=>value-start.point[index]));
  previewSiteCells=new Set();
  for(let i=0;i<=Math.ceil(length/3);i++){
    const sample=point.map((value,index)=>start.point[index]+(value-start.point[index])*Math.min(1,i*3/length));
    const at=nearestTile(...sample);
    if(at)previewSiteCells.add(at.join(','));
  }
  rebuildRules();draw();
  editing=true;
  try {
    const text=`(${start.tile.join(', ')}) → (${tile.join(', ')}) · 半径 ${params.radius} 采样\n${Math.round(start.height)} → ${Math.round(endpoint.height)}`;
    if(await previewWorkbench('预览坡道',text)){
      editing=false;
      await finishBrush([start.point,endpoint.point],'ramp',params);
    }
  } finally {
    editing=false;
    rampStart=null;
    previewSiteCells=null;
    $('modeHint').textContent='先选坡道起点，再选终点';
    rebuildRules();draw();
  }
}

async function pickCityPair(tile) {
  const city=citySites.find(site=>site.center[0]===tile[0]&&site.center[1]===tile[1]);
  if(!city){log('请选择都市中心格。',true);return;}
  if(pairStart===null) {
    pairStart=city.city;
    $('modeHint').textContent=`已选择 ${city.name}，请点另一座都市`;
    return;
  }
  if(pairStart===city.city){log('请选择另一座都市。',true);return;}
  const a=pairStart;
  pairStart=null;
  $('modeHint').textContent='先点击城市 A，再点击城市 B';
  await editSite({action:'link',city:a,other:city.city,enabled:!(data.cityLinks[a]??[]).includes(city.city)});
}

function applyProjectOptions(result) {
  state.heightStrokes = result.heightStrokes;
  [state.shiftX,state.shiftY] = result.alignment;
  [$('shiftX').value,$('shiftY').value] = result.alignment;
  for (const input of $('scenarioList').querySelectorAll('input')) {
    input.checked = result.scenarios.includes(Number(input.value));
  }
  activeDraft = result.name || null;
  $('exportName').value = activeDraft || '';
  selectedCells.clear();
  chosenSiteIds.clear();
  applyLayout(result,true,false);
  updateBatch();
  if(state.selected)jump(...state.selected);
}

function replaceList(select, options, placeholder) {
  const value = select.value;
  select.replaceChildren(new Option(placeholder,''),...options);
  if([...select.options].some(option=>option.value===value && !option.disabled)) select.value=value;
}

async function refreshProjectLists(offerRecovery=false) {
  if (!data) return;
  try {
    const drafts = await api('/api/drafts');
    replaceList($('draftList'),drafts.drafts.map(item => {
      const date = item.modified ? new Date(item.modified).toLocaleString() : '';
      const option=new Option(`${item.name}${item.error?' · 读取失败':item.matches?` · ${item.tiles} 格 · ${date}`:' · 基线不同'}`,item.name);
      option.disabled = !item.matches;
      return option;
    }),'选择已保存工程');
    if (offerRecovery && drafts.autosave?.matches && !editing) {
      editing=true;
      try {
        if (await askMapDecision('发现恢复点', '可以恢复上次尚未保存的编辑。','恢复编辑')) {
          applyProjectOptions(await api('/api/draft',{action:'restore'}));
          updateDirty(true);
        }
      } finally { editing=false; }
    }
  } catch (error) { log(error.message,true); }
  try {
    const profiles = await api('/api/profiles');
    currentProfile=profiles.active||null;
    replaceList($('profileList'),profiles.profiles.map(profile=>new Option(profile.name,profile.name)),'选择地图方案');
    if (profiles.active && [...$('profileList').options].some(option=>option.value===profiles.active)) {
      $('profileList').value=profiles.active;
    }
    window.chrome?.webview?.postMessage('MAP_PROFILE:'+(profiles.active || '原版地图'));
    updateDirty(unsavedProject);
  } catch(error) { log(`方案列表读取失败：${error.message}`,true); }
}

async function loadInitialOwners() {
  if ($('initialSite').hidden || !$('initialSite').open) return;
  const generation=++ownerRequest;
  const target=$('initialOwners');
  target.replaceChildren();
  const scenarios=projectSettings().scenarios;
  if(!scenarios.length)target.textContent='在工程与方案中勾选目标剧本';
  for(const id of scenarios) {
    const label=document.createElement('label'), select=document.createElement('select');
    label.textContent=`剧本 ${String(id).padStart(2,'0')} 的归属势力`;
    select.add(new Option('沿用落点原归属',''));
    select.add(new Option('无主','0'));
    target.append(label,select);
    label.htmlFor=select.id=`owner-${id}`;
    try {
      if(!forceCache.has(id))forceCache.set(id,await api(`/api/scenarios/${id}/forces`));
      if(generation!==ownerRequest)return;
      for(const force of forceCache.get(id).forces)select.add(new Option(force.name,force.id));
    } catch(error) {
      if(generation!==ownerRequest)return;
      log(`剧本 ${id} 势力读取失败：${error.message}`,true);
    }
    const requested=initialOwners.get(id);
    if(requested!=null&&[...select.options].some(option=>Number(option.value)===requested))select.value=requested;
    select.onchange=()=>select.value===''?initialOwners.delete(id):initialOwners.set(id,Number(select.value));
  }
}

function initialSiteOptions() {
  if($('siteKind').value==='15')return undefined;
  return {durability:+$('initialDurability').value,
    income:['initialGold','initialFood','initialTroops'].map(id=>$(id).value===''?null:Number($(id).value)),
    owners:Object.fromEntries(projectSettings().scenarios.filter(id=>initialOwners.has(id)).map(id=>[id,initialOwners.get(id)]))};
}

async function loadScenarioList() {
  try {
    const result=await api('/api/scenarios');
    const list=$('scenarioList');
    list.replaceChildren();
    for(const entry of result.scenarios) {
      const label=document.createElement('label'), check=document.createElement('input');
      label.className='check';
      check.type='checkbox';check.value=entry.id;check.disabled=!!entry.error;check.checked=!entry.error && entry.id===1;
      label.append(check,document.createTextNode(`${String(entry.id).padStart(2,'0')} · ${entry.title ?? entry.error}`));
      list.append(label);
    }
    if(!result.scenarios.length)list.textContent='未找到可用剧本';
  } catch(error) { log(`剧本目录读取失败：${error.message}`,true); }
}

function exportSettings() {
  return {scenarios:projectSettings().scenarios,shiftX:state.shiftX,shiftY:state.shiftY,
    cleanup:{plants:$('clearPlants').checked,rocks:$('clearRocks').checked,decals:$('clearDecals').checked}};
}

async function projectAction(action, saveAs=false) {
  if (editing || !mesh) return;
  editing=true;
  try {
    const name = action === 'load' ? $('draftList').value : saveAs ? $('exportName').value.trim() : activeDraft || $('exportName').value.trim();
    if (!name) { log('请选择工程或输入名称。',true); return; }
    if (action === 'load') {
      if (unsavedProject && !await askMapDecision('打开工程',`打开「${name}」会替换尚未保存的编辑。`,'打开工程')) return;
      const result=await api('/api/draft',{action,name});
      clearTimeout(autosaveTimer);
      applyProjectOptions(result);
      updateDirty(false);
      log(`已打开工程「${name}」`);
    } else {
      await api('/api/draft',{action:'save',name,overwrite:!saveAs && activeDraft===name,...projectSettings()});
      clearTimeout(autosaveTimer);
      activeDraft=name;
      updateDirty(false);
      log(`已保存工程「${name}」`);
      await refreshProjectLists();
    }
  } catch(error) { log(error.message,true); }
  finally { editing=false; }
}

async function profileAction(action) {
  if (editing || !mesh) return;
  editing=true;
  let gameWrite = false;
  let review = null;
  try {
    const name = action==='save' ? $('exportName').value.trim() : $('profileList').value;
    if (action!=='restore' && !name) { log('请输入方案名称或选择已保存的方案。',true); return; }
    if (action==='activate' || action==='restore') {
      const title=action==='activate'?`启用「${name}」`:'恢复原版地图';
      if(action==='restore')review=await api('/api/profile',{action:'restore-preview',game:data.game});
      let text=`目标：${data.game}\n该目录所有剧本会切换共用地图，游戏必须关闭。${unsavedProject?'\n画布有未保存改动，切换后会重新读取。':''}`;
      const extras=review?.legacyChanges.filter(row=>row.kind!=='core')??[];
      const choices=extras.filter(row=>row.kind==='scenario').map(row=>row.path);
      if(extras.some(row=>row.kind==='scene'))choices.push({value:'@scene',label:'一并恢复 KIDS 场景索引和分卷'});
      if(review?.legacyChanges.length) {
        const summaries=review.legacyChanges.map(row=>`${row.path}\n当前 ${row.current.slice(0,12)} → 备份 ${row.original.slice(0,12)}`);
        text+=`\n\n该目录无启用记录。以下文件与原始备份不同，可能来自旧版工具或外部修改。确认后恢复共享地图。可另行勾选确需恢复的剧本和场景资源。\n\n${summaries.join('\n')}`;
      }
      if (!await askMapDecision(title,text,'确认切换',false,choices)) return;
      if(unsavedProject) {
        clearTimeout(autosaveTimer);
        await api('/api/draft',{action:'autosave',name:activeDraft||undefined,...projectSettings()});
      }
      await beginHostSave();
      gameWrite = true;
    }
    log(action==='save'?'正在生成地图方案…':action==='export'?'正在导出地图方案…':'正在核对并切换地图…');
    const checked=[...$('decisionChoices').querySelectorAll('input:checked')].map(input=>input.value);
    const restoreExtras=checked.flatMap(value=>value==='@scene'
      ?review.legacyChanges.filter(row=>row.kind==='scene').map(row=>row.path):[value]);
    const result=await api('/api/profile',{action,name,game:data.game,confirm:gameWrite,revision:review?.revision,
      restoreExtras,...exportSettings()});
    const detail=result.retained?.length?`保留了 ${result.retained.length} 个未勾选的剧本或场景文件。`:'';
    log(result.output?`已保存到 ${result.output}`:result.files?.length?
      `已切换 ${result.files.length} 个文件。${detail}`:`没有文件需要替换。${detail}`);
    if(gameWrite) {
      clearTimeout(autosaveTimer);
      if(result.files?.length) {
        await api('/api/open',{game:data.game});
        location.reload();
      } else await refreshProjectLists();
    } else await refreshProjectLists();
  } catch(error) {
    if(error.code!=='missing-baseline' || !await offerBaselineMigration(error)) log(error.message,true);
  }
  finally {
    if (gameWrite) window.chrome?.webview?.postMessage('MAP_SAVE_END');
    editing=false;
  }
}

async function offerBaselineMigration(error) {
  if(!Array.isArray(error.missingBaseline)||!error.missingBaseline.length)return false;
  try {
    const paths=error.missingBaseline;
    const preview=await api('/api/profile',{action:'baseline-preview',game:data.game,paths});
    const files=preview.missingBaseline.map(row=>`${row.path}　${row.current.slice(0,12)}`).join('\n');
    const message=`这些文件没有原始备份。确认后只把当前文件复制进备份，保留已有备份和游戏目录。\n请核对当前文件可以用作恢复来源。\n\n${files}`;
    if(!await askMapDecision('补存原始备份',message,'补存原件'))return false;
    const result=await api('/api/profile',{action:'baseline-add',game:data.game,paths,revision:preview.revision,confirm:true});
    log(`已补存 ${result.files.length} 个原件。可以重试刚才的操作。`);
    return true;
  } catch(failure) { log(`原件补存失败：${failure.message}`,true);return false; }
}

function setupWorkbench() {
  for(const button of document.querySelectorAll('.tool-modes button[data-mode]')) button.onclick=()=>selectMode(button.dataset.mode);
  for(const button of document.querySelectorAll('[data-panel]')) button.onclick=()=>selectPanel(button.dataset.panel);
  $('brushTool').onchange=()=>setBrushKind($('brushTool').value);
  $('treeToggle').onclick=()=>{
    const closed=document.querySelector('.workspace').classList.toggle('tree-closed');
    $('treeToggle').setAttribute('aria-expanded',String(!closed));
    draw();
  };
  $('treeFilter').oninput=renderMapTree;
  $('treeScope').onchange=renderMapTree;
  $('mapSearch').onkeydown=event=>{if(event.key==='Enter')searchMap();};
  $('topView').onclick=()=>{camera.el=Math.PI/2-.0001;camera.az=0;draw();};
  $('historyUndo').onclick=()=>travelHistory('undo');
  $('historyRedo').onclick=()=>travelHistory('redo');
  $('refreshChecks').onclick=()=>queueChecks(0);
  for(const id of ['cityLines','regionLines']) $(id).onchange=()=>draw();
  $('previewApply').onclick=()=>finishPreview(true);
  $('previewCancel').onclick=()=>finishPreview(false);
  $('logToggle').onclick=()=>{
    const drawer=$('logDrawer');
    drawer.hidden=!drawer.hidden;
    $('logToggle').textContent=drawer.hidden?'▸ 日志':'▾ 日志';
    $('logToggle').setAttribute('aria-expanded',String(!drawer.hidden));
    draw();
  };
  $('errorsOnly').onchange=()=>$('logDrawer').classList.toggle('errors-only',$('errorsOnly').checked);
  $('copyLog').onclick=async()=>{
    const text=[...$('log').children].filter(item=>!$('errorsOnly').checked||item.classList.contains('danger')).map(item=>item.textContent).join('\n');
    try { await navigator.clipboard.writeText(text); log('已复制日志'); }
    catch(error) { log(error.message,true); }
  };
  $('renameSiteValue').oninput=()=>$('renameLimit').textContent=`余 ${$('renameSiteValue').maxLength-$('renameSiteValue').value.length} 字`;
  $('renameSite').onclick=()=>{ const site=currentSite(); if(site) return editSite({action:'rename',id:site.id,name:$('renameSiteValue').value}); };
  $('wallTool').onclick=()=>{
    const site=currentSite();
    if(site?.kind!==17)return;
    wallEditing=!wallEditing;
    pairEditing=false;
    $('wallTool').classList.toggle('active',wallEditing);
    $('pairTool').classList.remove('active');
    $('modeHint').textContent=wallEditing?'关墙：左键绘制，Shift＋左键或右键擦除':modeHints.site;
    rebuildRules();draw();
  };
  $('pairTool').onclick=()=>{
    pairEditing=!pairEditing;
    wallEditing=false;
    pairStart=null;
    $('pairTool').classList.toggle('active',pairEditing);
    $('wallTool').classList.remove('active');
    $('modeHint').textContent=pairEditing?'先点击城市 A，再点击城市 B':modeHints.site;
    rebuildRules();draw();
  };
  $('saveDraft').onclick=()=>projectAction('save');
  $('saveDraftAs').onclick=()=>projectAction('save',true);
  $('loadDraft').onclick=()=>projectAction('load');
  $('autoAlignCurrent').onclick=()=>{
    $('gamePath').value=data.game;
    $('openBtn').click();
  };
  $('saveProfile').onclick=()=>profileAction('save');
  $('activateProfile').onclick=()=>profileAction('activate');
  $('restoreProfile').onclick=()=>profileAction('restore');
  $('exportProfile').onclick=()=>profileAction('export');
  $('scenarioList').onchange=()=>{noteWorkbenchEdit();void loadInitialOwners();};
  $('initialSite').ontoggle=()=>void loadInitialOwners();
  document.addEventListener('pointerdown',event=>{
    if(!$('treeMenu').contains(event.target))$('treeMenu').hidden=true;
    if(!$('layers').contains(event.target))$('layers').open=false;
  });
  window.addEventListener('keydown',event=>{
    if(event.defaultPrevented || event.isComposing || $('mapDecision').open)return;
    if(event.key==='Escape') {
      if(previewDecision)finishPreview(false);
      else if(pointer)cancelBrush();
      else if(rampStart){rampStart=null;setBrushKind('ramp');}
      else if(selectedCells.size){selectedCells.clear();updateBatch();}
      else if(!$('treeMenu').hidden)$('treeMenu').hidden=true;
      else if($('layers').open)$('layers').open=false;
      else selectMode('inspect');
      return;
    }
    if(event.ctrlKey && event.key.toLowerCase()==='k'){event.preventDefault();$('mapSearch').focus();$('mapSearch').select();return;}
    if(event.target instanceof Element && event.target.closest('input,select,textarea,[contenteditable=true]'))return;
    const key=event.key.toLowerCase();
    if(key===' ' && !(event.target instanceof HTMLButtonElement)) {event.preventDefault();spacePan=true;}
    else if(event.ctrlKey && (key==='z'||key==='y')){
      event.preventDefault();void travelHistory(key==='y'||event.shiftKey?'redo':'undo');
    } else if(!event.ctrlKey && /^[1-5]$/.test(key) && !editing) {
      selectMode(['inspect','terrain','raise','area','site'][Number(key)-1]);
    } else if(key==='['||key===']') {
      const input=$(brushModes.raise.some(([mode])=>mode===state.mode)?'heightRadius':'tileRadius');
      input.value=Math.max(Number(input.min),Math.min(Number(input.max),Number(input.value)+(key==='['?-1:1)));
      input.dispatchEvent(new Event('input'));
    }
  });
  window.addEventListener('keyup',event=>{if(event.key===' ')spacePan=false;});
  window.addEventListener('blur',()=>{spacePan=false;});
  window.chrome?.webview?.addEventListener('message',event=>{if(event.data==='MAP_OPEN_PROFILES')selectPanel('profiles');});
}
