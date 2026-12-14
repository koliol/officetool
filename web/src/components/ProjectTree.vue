<script setup>
import { computed, nextTick, onBeforeUnmount, onMounted, reactive, ref, watch } from 'vue'
import { ElMessageBox } from 'element-plus'
import { ElMessage } from '../ui/message'
import { useAppStore } from '../store'
import { useAuthStore, LEVELS } from '../auth'

/**
 * 左侧目录：项目（一级）→ 检项（二级）。
 *
 * ── 为什么不用 el-tree ────────────────────────────────────────────────
 * 之前用 el-tree 时，每个节点的操作只有一行悬停才出现的「删除」文字，
 * 新建入口又在顶部，用户看不出「这个项目下能做什么、我现在在哪一层」。
 * 这里改成自绘的两级列表：
 *   · 每个节点右侧固定一个「⋯」菜单，新建检项 / 删除都在**该节点自己的**菜单里，
 *     想对哪个项目动手就在哪一行操作，不用先选中再去顶部找；
 *   · 选中态用左侧 4px 主色竖条 + 底色，项目与检项分别有不同的图标与缩进；
 *   · 顺带修掉 el-tree `node-key="name"` 的隐患：跨项目同名检项会互相串选中态，
 *     现在改为「项目名 + 检项名」联合判定。
 *
 * 权限门与后端 ProjectCatalogService 一一对应：
 *   · 新建项目 —— 只有系统管理员（新项目还没有检项，无从按项目授权）
 *   · 新建 / 删除检项、删除项目 —— 需要该项目下**所有**检项都有 Manage
 * 前端只知道可见的检项，所以这里是保守判断，真正的拦截在服务端。
 */
const __t0 = typeof performance !== 'undefined' ? performance.now() : 0
const store = useAppStore()
const auth = useAuthStore()

onMounted(() => {
  console.log('[t] tree mounted', Math.round(performance.now() - __t0), 'projects', store.projects.length)
})

const canCreateProject = computed(() => !auth.authEnabled || auth.isSystemAdmin)

const canManageProject = (projectId) => auth.canManageProjectStructure(projectId)
const canDeleteCheck = (check) => auth.levelOfCheck(check.id) >= LEVELS.Manage

const currentProjectId = computed(
  () => store.projects.find((p) => p.name === store.currentProject)?.id,
)

const canCreateCheck = computed(
  () => Boolean(currentProjectId.value) && canManageProject(currentProjectId.value),
)

const projectDialog = reactive({ visible: false, name: '', busy: false })
const checkDialog = reactive({ visible: false, name: '', busy: false })
const keyword = ref('')

/**
 * 折叠状态用「已折叠项目名」记录，而不是「已展开」。
 *
 * 项目/检项多了以后（现在 79 项目 / 747 检项），默认全部展开会让首屏一次性
 * 实例化几百个检项行和同数量的下拉菜单组件，明显拖慢页面。改为：首次加载
 * 只展开当前选中的项目，其余收起；用户点「展开」再按需渲染。
 */
const collapsed = ref(new Set())
const treeInitialized = ref(false)

watch(
  () => store.projects,
  (list) => {
    if (!Array.isArray(list) || list.length === 0 || treeInitialized.value) return
    treeInitialized.value = true
    const keep = store.currentProject
    collapsed.value = new Set(list.filter((p) => p.name !== keep).map((p) => p.name))
  },
  { immediate: true },
)

function isExpanded(name) {
  return !collapsed.value.has(name)
}

function toggle(name) {
  const next = new Set(collapsed.value)
  if (next.has(name)) {
    next.delete(name)
  } else {
    next.add(name)
  }
  collapsed.value = next
}

/** 选中项目时自动展开，避免"点了却看不到检项" */
function ensureExpanded(name) {
  if (!name || !collapsed.value.has(name)) return
  const next = new Set(collapsed.value)
  next.delete(name)
  collapsed.value = next
}

function expandAll() {
  collapsed.value = new Set()
}

function collapseAll() {
  collapsed.value = new Set(store.projects.map((p) => p.name))
}

const filteredProjects = computed(() => {
  const kw = keyword.value.trim().toLowerCase()
  if (!kw) return store.projects
  return store.projects.filter((p) => p.name.toLowerCase().includes(kw))
})

/* ── 虚拟滚动 ──────────────────────────────────────────────────
 * 项目多了以后，展开全部会有上千行；一次性挂载既慢又占内存。
 * 这里把树摊平成「项目行 + 检项行 + 空提示行」的一维数组，
 * 只渲染可视区（含上下缓冲），滚动时用 translateY 平移窗口。
 * 行高必须固定，否则算不出偏移量。
 */
const PROJECT_H = 34
const CHECK_H = 32
const EMPTY_H = 40
const OVERSCAN = 4

const flatRows = computed(() => {
  const rows = []

  for (const project of filteredProjects.value) {
    rows.push({ kind: 'project', key: 'p' + project.id, project, h: PROJECT_H })

    if (!isExpanded(project.name)) continue

    const checks = project.checks ?? []

    if (checks.length === 0) {
      rows.push({ kind: 'empty', key: 'e' + project.id, project, h: EMPTY_H })
      continue
    }

    for (const check of checks) {
      rows.push({
        kind: 'check',
        key: project.name + '/' + check.name,
        project,
        check,
        h: CHECK_H,
      })
    }
  }

  return rows
})

/** 每行顶部偏移，末尾多存一个总高度 */
const rowOffsets = computed(() => {
  const offsets = []
  let acc = 0

  for (const row of flatRows.value) {
    offsets.push(acc)
    acc += row.h
  }

  offsets.push(acc)
  return offsets
})

const totalHeight = computed(() => rowOffsets.value[rowOffsets.value.length - 1] ?? 0)

const scrollRef = ref(null)
const scrollTop = ref(0)
const viewportHeight = ref(600)

let rafId = 0
let resizeObserver = null

function onScroll(event) {
  const top = event.target.scrollTop

  if (rafId) cancelAnimationFrame(rafId)
  rafId = requestAnimationFrame(() => {
    scrollTop.value = top
  })
}

function measureViewport() {
  const el = scrollRef.value
  if (el) viewportHeight.value = el.clientHeight || 600
}

function startIndex() {
  const top = scrollTop.value
  const offsets = rowOffsets.value
  let lo = 0
  let hi = flatRows.value.length - 1
  let ans = 0

  while (lo <= hi) {
    const mid = (lo + hi) >> 1
    if ((offsets[mid] ?? 0) <= top) {
      ans = mid
      lo = mid + 1
    } else {
      hi = mid - 1
    }
  }

  return Math.max(0, ans - OVERSCAN)
}

const visibleRows = computed(() => {
  const start = startIndex()
  const limit = scrollTop.value + viewportHeight.value
  const offsets = rowOffsets.value

  let end = start
  while (end < flatRows.value.length && (offsets[end] ?? 0) < limit) end += 1

  return flatRows.value.slice(start, Math.min(flatRows.value.length, end + OVERSCAN))
})

const padTop = computed(() => rowOffsets.value[startIndex()] ?? 0)

onMounted(() => {
  measureViewport()

  if (typeof ResizeObserver !== 'undefined' && scrollRef.value) {
    resizeObserver = new ResizeObserver(measureViewport)
    resizeObserver.observe(scrollRef.value)
  }
})

onBeforeUnmount(() => {
  if (rafId) cancelAnimationFrame(rafId)
  resizeObserver?.disconnect()
})

// 展开/收起或筛选后总高度会变，滚动位置可能越界，拉回来
watch(totalHeight, async () => {
  await nextTick()
  const el = scrollRef.value
  if (el && el.scrollTop > totalHeight.value) {
    el.scrollTop = Math.max(0, totalHeight.value - el.clientHeight)
  }
})

const totalChecks = computed(() =>
  store.projects.reduce((sum, p) => sum + (p.checks?.length || 0), 0),
)

const isProjectActive = (project) =>
  store.currentProject === project.name && !store.currentCheck

const isCheckActive = (project, check) =>
  store.currentProject === project.name && store.currentCheck === check.name

async function pickProject(project) {
  ensureExpanded(project.name)
  await store.pick(project.name, '')
}

async function pickCheck(project, check) {
  ensureExpanded(project.name)
  await store.pick(project.name, check.name)
}

function openProjectDialog() {
  if (!canCreateProject.value) {
    ElMessage.warning('新建项目需要系统管理员权限（新项目尚未授权，无从按项目判权）')
    return
  }

  projectDialog.name = ''
  projectDialog.visible = true
}

async function submitProject() {
  const name = projectDialog.name.trim()
  if (!name) {
    ElMessage.warning('请输入项目编码')
    return
  }
  // 与后端一致的编码规则，提前拦掉明显错误
  if (!/^[A-Za-z0-9_-]+$/.test(name)) {
    ElMessage.error('项目编码只允许字母、数字、下划线、短横线')
    return
  }

  projectDialog.busy = true
  try {
    await store.createProject(name)
    ElMessage.success(`项目已创建：${name}`)
    projectDialog.visible = false
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '创建失败')
  } finally {
    projectDialog.busy = false
  }
}

async function openCheckDialog(projectName = '') {
  // 从某个项目的「⋯ → 新建检项」进来时，先把范围切到该项目，
  // 否则新建出来的检项会挂到当前选中的另一个项目下（用户会以为点错了）。
  if (projectName && projectName !== store.currentProject) {
    await store.pick(projectName, '')
  }

  if (!store.currentProject) {
    ElMessage.warning('请先选择一个项目')
    return
  }

  if (!canCreateCheck.value) {
    ElMessage.warning(
      `无权在「${store.currentProject}」下新建检项（需对该项目下所有检项具备管理权限）`,
    )
    return
  }

  checkDialog.name = ''
  checkDialog.visible = true
}

async function submitCheck() {
  const name = checkDialog.name.trim()
  if (!name) {
    ElMessage.warning('请输入检项编码')
    return
  }
  if (!/^[A-Za-z0-9_-]+$/.test(name)) {
    ElMessage.error('检项编码只允许字母、数字、下划线、短横线')
    return
  }

  checkDialog.busy = true
  try {
    await store.createCheck(name)
    ElMessage.success(`检项已创建：${name}`)
    checkDialog.visible = false
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '创建失败')
  } finally {
    checkDialog.busy = false
  }
}

async function removeProject(project) {
  if (!canManageProject(project.id)) {
    ElMessage.warning(`无权删除「${project.name}」（需对该项目下所有检项具备管理权限）`)
    return
  }

  try {
    await ElMessageBox.confirm(
      `确认删除项目「${project.name}」？目录非空时后端会拒绝删除。`,
      '删除项目',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  try {
    await store.removeProject(project.name)
    ElMessage.success('项目已删除')
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '删除失败')
  }
}

async function removeCheck(project, check) {
  if (!canDeleteCheck(check)) {
    ElMessage.warning(`无权删除检项「${check.name}」（需具备管理权限）`)
    return
  }

  try {
    await ElMessageBox.confirm(
      `确认删除检项「${check.name}」？目录非空时后端会拒绝删除。`,
      '删除检项',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  try {
    await store.pick(project.name, check.name)
    await store.removeCheck(check.name)
    ElMessage.success('检项已删除')
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '删除失败')
  }
}

/** 节点菜单命令：同一个入口里放"能对这个节点做的事"，避免操作与目标脱节 */
/** 中文名编辑：编码不改，只改显示名，留空即回到显示编码 */
const renameDialog = reactive({
  visible: false,
  busy: false,
  value: '',
  type: 'project',
  project: null,
  check: null,
  title: '',
  code: '',
})

function openRenameDialog({ type, project, check = null }) {
  renameDialog.type = type
  renameDialog.project = project
  renameDialog.check = check
  renameDialog.visible = true
  renameDialog.busy = false
  renameDialog.value = (type === 'project' ? project.displayName : check.displayName) || ''
  renameDialog.title = type === 'project' ? `设置项目中文名` : `设置检项中文名`
  renameDialog.code = type === 'project' ? project.name : `${project.name} / ${check.name}`
}

async function submitRename() {
  renameDialog.busy = true

  try {
    if (renameDialog.type === 'project') {
      await displayNameApi.setProject(renameDialog.project.name, renameDialog.value.trim())
    } else {
      await displayNameApi.setCheck(
        renameDialog.project.name,
        renameDialog.check.name,
        renameDialog.value.trim(),
      )
    }

    ElMessage.success('已更新')
    renameDialog.visible = false
    await store.loadProjects()
  } catch (error) {
    ElMessage.error(error?.message || error.friendlyMessage || '更新失败')
  } finally {
    renameDialog.busy = false
  }
}

function onProjectCommand(command, project) {
  if (command === 'rename') {
    openRenameDialog({ type: 'project', project })
  } else if (command === 'new-check') {
    openCheckDialog(project.name)
  } else if (command === 'remove') {
    removeProject(project)
  }
}

function onCheckCommand(command, project, check) {
  if (command === 'rename') {
    openRenameDialog({ type: 'check', project, check })
  } else if (command === 'remove') {
    removeCheck(project, check)
  }
}
</script>

<template>
  <div class="tree-panel">
    <div class="ot-panel__head tree-head">
      <h2 class="ot-panel__title">
        目录
        <span class="ot-count">{{ store.projects.length }}</span>
      </h2>

      <div class="tree-head__actions">
        <el-tooltip
          v-if="!canCreateProject"
          content="仅系统管理员可新建项目"
          placement="bottom"
        >
          <span>
            <el-button size="small" type="primary" disabled>
              <el-icon><FolderAdd /></el-icon>&nbsp;新建
            </el-button>
          </span>
        </el-tooltip>

        <el-dropdown v-else trigger="click" @command="(cmd) => cmd === 'project' ? openProjectDialog() : openCheckDialog()">
          <el-button size="small" type="primary">
            <el-icon><Plus /></el-icon>&nbsp;新建
            <el-icon class="el-icon--right"><ArrowDown /></el-icon>
          </el-button>
          <template #dropdown>
            <el-dropdown-menu>
              <el-dropdown-item command="project">新建项目</el-dropdown-item>
              <el-dropdown-item command="check" :disabled="!canCreateCheck">
                新建检项{{ store.currentProject ? `（${store.currentProject}）` : '' }}
              </el-dropdown-item>
            </el-dropdown-menu>
          </template>
        </el-dropdown>
      </div>
    </div>

    <div class="tree-filter">
      <el-input v-model="keyword" size="small" placeholder="筛选项目编码" clearable>
        <template #prefix>
          <el-icon><Search /></el-icon>
        </template>
      </el-input>

      <div class="tree-tools">
        <button class="link-btn" type="button" @click="expandAll">展开</button>
        <span class="dot">·</span>
        <button class="link-btn" type="button" @click="collapseAll">收起</button>
        <span class="tree-total">{{ totalChecks }} 个检项</span>
      </div>
    </div>

    <div ref="scrollRef" class="tree-scroll" @scroll.passive="onScroll">
      <div v-if="!filteredProjects.length" class="tree-empty">
        <el-icon :size="26"><FolderOpened /></el-icon>
        <p v-if="keyword">没有匹配「{{ keyword }}」的项目</p>
        <p v-else>还没有任何项目</p>
        <el-button v-if="!keyword && canCreateProject" type="primary" size="small" @click="openProjectDialog">
          创建第一个项目
        </el-button>
      </div>

      <div v-else class="tree-virtual" :style="{ height: totalHeight + 'px' }">
        <div class="tree-window" :style="{ transform: 'translateY(' + padTop + 'px)' }">
          <template v-for="row in visibleRows" :key="row.key">
            <!-- 项目行 -->
            <div
              v-if="row.kind === 'project'"
              class="node is-project"
              :class="{ 'is-active': isProjectActive(row.project) }"
              @click="pickProject(row.project)"
            >
              <button
                class="caret"
                type="button"
                :title="isExpanded(row.project.name) ? '收起' : '展开'"
                @click.stop="toggle(row.project.name)"
              >
                <el-icon :class="{ 'is-open': isExpanded(row.project.name) }"><ArrowRight /></el-icon>
              </button>

              <el-icon class="node-icon"><FolderFilled /></el-icon>
              <span class="node-name" :title="row.project.name">
                {{ row.project.displayName || row.project.name }}
              </span>
              <span class="node-count">{{ row.project.checks?.length || 0 }}</span>

              <el-dropdown
                trigger="click"
                placement="bottom-end"
                @command="(cmd) => onProjectCommand(cmd, row.project)"
              >
                <button class="node-menu" type="button" title="该项目可执行的操作" @click.stop>
                  <el-icon><MoreFilled /></el-icon>
                </button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item command="rename" :disabled="!canManageProject(row.project.id)">
                      设置中文名
                    </el-dropdown-item>
                    <el-dropdown-item command="new-check" :disabled="!canManageProject(row.project.id)">
                      新建检项
                    </el-dropdown-item>
                    <el-dropdown-item command="remove" divided :disabled="!canManageProject(row.project.id)">
                      删除项目
                    </el-dropdown-item>
                  </el-dropdown-menu>
                </template>
              </el-dropdown>
            </div>

            <!-- 检项行 -->
            <div
              v-else-if="row.kind === 'check'"
              class="node is-check"
              :class="{ 'is-active': isCheckActive(row.project, row.check) }"
              @click="pickCheck(row.project, row.check)"
            >
              <span class="branch" aria-hidden="true"></span>
              <span class="check-dot" aria-hidden="true"></span>
              <span class="node-name" :title="row.check.name">
                {{ row.check.displayName || row.check.name }}
              </span>

              <el-dropdown
                trigger="click"
                placement="bottom-end"
                @command="(cmd) => onCheckCommand(cmd, row.project, row.check)"
              >
                <button class="node-menu" type="button" title="该检项可执行的操作" @click.stop>
                  <el-icon><MoreFilled /></el-icon>
                </button>
                <template #dropdown>
                  <el-dropdown-menu>
                    <el-dropdown-item command="rename">设置中文名</el-dropdown-item>
                    <el-dropdown-item command="remove" divided :disabled="!canDeleteCheck(row.check)">
                      删除检项
                    </el-dropdown-item>
                  </el-dropdown-menu>
                </template>
              </el-dropdown>
            </div>

            <!-- 空项目：提示新建第一个检项 -->
            <button
              v-else
              class="check-empty"
              type="button"
              :disabled="!canManageProject(row.project.id)"
              @click="openCheckDialog(row.project.name)"
            >
              尚无检项，点击新建第一个
            </button>
          </template>
        </div>
      </div>
    </div>

    <div class="tree-foot">
      <el-icon><InfoFilled /></el-icon>
      <span>点项目看全部检项，点检项只看单个目录</span>
    </div>

    <el-dialog v-model="projectDialog.visible" title="新建项目" width="440px">
      <el-form label-width="90px" @submit.prevent>
        <el-form-item label="项目编码">
          <el-input
            v-model="projectDialog.name"
            placeholder="如 QLS2409"
            maxlength="64"
            @keyup.enter="submitProject"
          />
        </el-form-item>
        <p class="dialog-hint">
          仅允许字母、数字、下划线、短横线。将同时创建模板库、数据目录、附件目录与提取规则目录。
        </p>
      </el-form>
      <template #footer>
        <el-button @click="projectDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="projectDialog.busy" @click="submitProject">创建</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="checkDialog.visible" title="新建检项" width="440px">
      <el-form label-width="90px" @submit.prevent>
        <el-form-item label="所属项目">
          <el-input :model-value="store.currentProject" disabled />
        </el-form-item>
        <el-form-item label="检项编码">
          <el-input
            v-model="checkDialog.name"
            placeholder="如 SEC"
            maxlength="64"
            @keyup.enter="submitCheck"
          />
        </el-form-item>
        <p class="dialog-hint">检项是项目下的一级目录，模板、文档、附件、规则都按它分文件夹存放。</p>
      </el-form>
      <template #footer>
        <el-button @click="checkDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="checkDialog.busy" @click="submitCheck">创建</el-button>
      </template>
    </el-dialog>

    <el-dialog v-model="renameDialog.visible" :title="renameDialog.title" width="420px" append-to-body>
      <el-form label-width="80px">
        <el-form-item label="编码">
          <span class="ot-mono">{{ renameDialog.code }}</span>
        </el-form-item>
        <el-form-item label="中文名">
          <el-input
            v-model="renameDialog.value"
            placeholder="如 不溶性微粒；留空则显示编码"
            @keyup.enter="submitRename"
          />
        </el-form-item>
      </el-form>

      <p class="rename-hint">
        中文名只影响界面显示；编码仍用于目录、记录号与导入，不会变。
      </p>

      <template #footer>
        <el-button @click="renameDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="renameDialog.busy" @click="submitRename">保存</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.rename-hint {
  margin: 4px 0 0;
  font-size: 12px;
  line-height: 1.6;
  color: var(--ot-text-faint, #94a3b8);
}

.tree-panel {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.tree-head {
  padding: 12px 14px;
}

.tree-head__actions {
  margin-left: auto;
}

.tree-filter {
  padding: 10px 14px 6px;
  flex: none;
}

.tree-tools {
  display: flex;
  align-items: center;
  gap: 6px;
  margin-top: 8px;
  font-size: 12px;
  color: var(--ot-text-faint);
}

.link-btn {
  border: none;
  background: none;
  padding: 0;
  font-size: 12px;
  font-weight: 600;
  color: var(--ot-primary);
  cursor: pointer;
}

.link-btn:hover {
  color: var(--ot-primary-dark);
  text-decoration: underline;
}

.tree-tools .dot {
  color: var(--ot-border);
}

.tree-total {
  margin-left: auto;
  font-variant-numeric: tabular-nums;
}

.tree-scroll {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 4px 8px 8px;
  position: relative;
}

/* 虚拟列表：外层撑出总高度，窗口按 translateY 定位 */
.tree-virtual {
  position: relative;
  width: 100%;
}

.tree-window {
  position: absolute;
  top: 0;
  left: 0;
  right: 0;
  will-change: transform;
}

/* 行高必须与脚本里的 PROJECT_H / CHECK_H / EMPTY_H 一致 */
.node.is-project {
  height: 34px;
  padding-top: 0;
  padding-bottom: 0;
}

.node.is-check {
  height: 32px;
  padding-top: 0;
  padding-bottom: 0;
}

.check-empty {
  height: 40px;
  width: 100%;
}

.tree-empty {
  padding: 40px 12px;
  text-align: center;
  color: var(--ot-text-faint);
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 10px;
  font-size: 13px;
}

.tree-empty p {
  margin: 0;
}

/* ── 节点 ─────────────────────────────────────────────────────── */

.node {
  position: relative;
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 7px 8px;
  border-radius: 6px;
  cursor: pointer;
  user-select: none;
  border-left: 4px solid transparent;
  transition: background-color 0.12s, border-color 0.12s;
}

.node:hover {
  background: var(--ot-surface-2);
}

.node.is-active {
  background: var(--ot-primary-soft);
  border-left-color: var(--ot-primary);
}

.node.is-active .node-name {
  color: var(--ot-primary-dark);
  font-weight: 700;
}

.node.is-project {
  font-size: 13.5px;
  font-weight: 700;
  color: var(--ot-text);
}

.node.is-check {
  margin-left: 18px;
  padding-left: 10px;
  font-size: 13px;
  font-weight: 500;
  color: var(--ot-text-muted);
}

.caret {
  width: 18px;
  height: 18px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  border: none;
  background: none;
  color: var(--ot-text-muted);
  cursor: pointer;
  flex: none;
}

.caret:hover {
  color: var(--ot-primary);
}

.caret .el-icon {
  transition: transform 0.15s;
}

.caret .el-icon.is-open {
  transform: rotate(90deg);
}

.node-icon {
  color: #b45309;
  flex: none;
}

.node-name {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.node-count {
  flex: none;
  min-width: 20px;
  height: 18px;
  padding: 0 6px;
  border-radius: 9px;
  background: var(--ot-surface-3);
  color: var(--ot-text-muted);
  font-size: 11px;
  font-weight: 700;
  line-height: 18px;
  text-align: center;
  font-variant-numeric: tabular-nums;
}

.node.is-active .node-count {
  background: #fff;
  color: var(--ot-primary-dark);
}

/* 操作按钮常驻而不是悬停才出现：悬停显隐让「能对这里做什么」变成需要摸索的事 */
.node-menu {
  flex: none;
  width: 22px;
  height: 22px;
  display: inline-flex;
  align-items: center;
  justify-content: center;
  padding: 0;
  border: none;
  border-radius: 4px;
  background: transparent;
  color: var(--ot-text-faint);
  cursor: pointer;
}

.node-menu:hover {
  background: var(--ot-surface-3);
  color: var(--ot-text);
}

.check-list {
  padding-bottom: 4px;
}

/* 二级节点左侧的引导线：让"谁属于谁"不靠缩进猜 */
.branch {
  position: absolute;
  left: -10px;
  top: -6px;
  bottom: 50%;
  width: 10px;
  border-left: 1px solid var(--ot-border);
  border-bottom: 1px solid var(--ot-border);
  border-bottom-left-radius: 6px;
  pointer-events: none;
}

.check-dot {
  width: 6px;
  height: 6px;
  border-radius: 50%;
  background: var(--ot-border);
  flex: none;
}

.node.is-check.is-active .check-dot {
  background: var(--ot-primary);
}

.check-empty {
  display: block;
  width: calc(100% - 18px);
  margin: 2px 0 6px 28px;
  padding: 8px 10px;
  border: 1px dashed var(--ot-border);
  border-radius: 6px;
  background: transparent;
  color: var(--ot-text-faint);
  font-size: 12px;
  text-align: left;
  cursor: pointer;
}

.check-empty:hover:not(:disabled) {
  border-color: var(--ot-primary);
  color: var(--ot-primary);
  background: var(--ot-primary-soft);
}

.check-empty:disabled {
  cursor: not-allowed;
  opacity: 0.7;
}

.tree-foot {
  flex: none;
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 8px 14px;
  border-top: 1px solid var(--ot-border-soft);
  color: var(--ot-text-faint);
  font-size: 11.5px;
  background: var(--ot-surface-2);
}

.dialog-hint {
  margin: 0 0 0 90px;
  color: var(--ot-text-faint);
  font-size: 12px;
  line-height: 1.7;
}
</style>
