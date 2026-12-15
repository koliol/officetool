<script setup>
import { computed, onMounted, reactive, ref, watch } from 'vue'
import ImportPanel from '../components/eln/ImportPanel.vue'
import { ElMessageBox } from 'element-plus'
import { ElMessage } from '../ui/message'
import { current, navigate } from '../router'
import { elnApi, entityTrashApi, importSampleApi } from '../api'
import { useAppStore } from '../store'
import { useAuthStore } from '../auth'
import { pushNotice } from '../ui/notices'
import { formatTime } from '../ui/format'
import ProjectTree from '../components/ProjectTree.vue'

/**
 * 记录中心（新的工作台）。
 *
 * 左侧仍是项目/检项目录（点选即筛选），右侧换成**记录列表**：
 * ELN 时代的主对象是"一条条记录"，模板只是填写时的格式选择，
 * 所以模板库单独成页，不再和工作区搅在一起。
 */
const store = useAppStore()
const auth = useAuthStore()

const rows = ref([])
// 仅在 #/?debug=1 时用于定位首屏与返回时的耗时，不影响正常使用
const total = ref(0)
const loading = ref(false)

const filters = reactive({ status: '', page: 1, pageSize: 20 })

const createDialog = reactive({ visible: false, templateId: null, title: '', busy: false })
const templates = ref([])

/**
 * 新建记录可选模板：严格限定「本项目 + 本检项」+「平台 + 本检项」。
 * 其他项目、其他检项的模板不出现在下拉里；后端创建时还会再校验一次。
 */
const eligibleTemplates = computed(() => {
  const project = (store.projects || []).find((p) => p.name === store.currentProject)
  const check = store.currentCheck
  if (!project || !check) return []
  return templates.value.filter((t) => {
    if (!t.isEnabled) return false
    if (String(t.checkCode || '').toUpperCase() !== String(check).toUpperCase()) return false
    if (t.scope === 'Project') return t.projectId === project.id
    return t.scope === 'Platform'
  })
})

const scopeEmpty = computed(() => !store.currentProject)
const scopeNoCheck = computed(() => !store.currentCheck)

const statusOptions = [
  { value: '', label: '全部状态' },
  { value: 'Draft', label: '草稿' },
  { value: 'Submitted', label: '已提交' },
  { value: 'Voided', label: '已作废' },
]

const statusText = (status) =>
  ({ Draft: '草稿', Submitted: '已提交', Voided: '已作废' })[status] ?? status

const statusTagType = (status) =>
  ({ Draft: 'info', Submitted: 'success', Voided: 'danger' })[status] ?? 'info'

/** 胶囊显示中文名：编码只在下面表格与记录号里出现 */
const currentProjectLabel = computed(() => {
  const project = store.projects.find((p) => p.name === store.currentProject)
  return project?.displayName || store.currentProject
})

const currentCheckLabel = computed(() => {
  const project = store.projects.find((p) => p.name === store.currentProject)
  const check = project?.checks?.find((c) => c.name === store.currentCheck)
  return check?.displayName || store.currentCheck
})

/** 当前筛选条件指纹：缓存与它比对，条件变了就不复用旧结果 */
function listCacheKey() {
  return JSON.stringify([
    store.currentProject, store.currentCheck, filters.status, store.keyword, filters.page, filters.pageSize,
  ])
}

async function load({ silent = false } = {}) {
  const key = listCacheKey()
  const cache = store.recordListCache
  const hit = Boolean(cache && cache.key === key && Array.isArray(cache.items))

  // 命中缓存：立刻出内容、不转圈；随后仍在后台刷新，保证数据不旧
  if (hit) {
    rows.value = cache.items
    total.value = cache.total
    loading.value = false
  } else if (!silent) {
    loading.value = true
  }

  try {
    const result = await elnApi.records.list({
      project: store.currentProject || undefined,
      check: store.currentCheck || undefined,
      status: filters.status || undefined,
      keyword: store.keyword || undefined,
      page: filters.page,
      pageSize: filters.pageSize,
    })

    rows.value = result.items
    total.value = result.total
    store.recordListCache = { key, items: result.items, total: result.total }
  } catch (error) {
    // 有缓存就保持旧内容，不打断；没有才提示
    if (!hit) ElMessageError(error)
  } finally {
    loading.value = false

  }
}

function ElMessageError(error) {
  // 单独提出来的原因：列表失败不该打断页面（树还能用），
  // 用悬浮通知而不是 Message，避免反复触发堆一排
  pushNotice({
    key: 'record-list-error',
    type: 'error',
    title: '记录列表加载失败',
    description: error.friendlyMessage || '请稍后重试。',
  })
}

/** 导入项目/检项后刷新左侧目录树，否则用户以为没导进去。 */
async function afterImport() {
  await store.loadProjects?.()
}

const panelProjects = ref(null)
const panelChecks = ref(null)
const tableRef = ref(null)
const selectedRows = ref([])
const bulkDeleting = ref(false)

/** 下载导入示例：模板由后端按类目生成，前端只负责落盘 */
async function downloadSample(kind) {
  try {
    const { data } = await importSampleApi(kind)
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' })
    const url = URL.createObjectURL(blob)
    const a = document.createElement('a')
    a.href = url
    a.download = `${kind}-import-sample.json`
    a.click()
    URL.revokeObjectURL(url)
    ElMessage.success('已下载示例文件')
  } catch (error) {
    ElMessage.error(error?.message || '下载示例失败')
  }
}

function onSelectionChange(rows) {
  selectedRows.value = rows
}

/**
 * 批量删除：逐条移入回收站（30 天可恢复）。
 * 已提交的记录后端会拒绝，这里逐条计数而不是整批失败——
 * 一条被拒不该让其余 9 条白删。
 */
async function removeSelected() {
  const targets = selectedRows.value.slice()

  if (targets.length === 0) return

  try {
    await ElMessageBox.confirm(
      `将 ${targets.length} 条记录移入回收站（30 天内可恢复）。已提交的记录会被跳过。`,
      '删除所选记录',
      { type: 'warning', confirmButtonText: '删除', cancelButtonText: '取消' },
    )
  } catch {
    return
  }

  bulkDeleting.value = true
  let ok = 0
  let skipped = 0

  try {
    for (const row of targets) {
      try {
        await entityTrashApi.move('record', row.id)
        ok++
      } catch {
        skipped++
      }
    }

    if (skipped === 0) {
      ElMessage.success(`已移入回收站：${ok} 条`)
    } else {
      ElMessage.warning(`已移入回收站 ${ok} 条，跳过 ${skipped} 条（已提交或无权删除）`)
    }

    tableRef.value?.clearSelection?.()
    await load()
  } finally {
    bulkDeleting.value = false
  }
}

async function openCreate() {
  if (scopeEmpty.value || scopeNoCheck.value) {
    ElMessage.warning('请先在左侧选择具体的检项（记录挂在检项下）')
    return
  }

  createDialog.visible = true
  createDialog.templateId = null
  createDialog.title = ''

  try {
    templates.value = await elnApi.templates.list({})
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '模板加载失败')
  }
}

async function submitCreate() {
  if (!createDialog.templateId) {
    ElMessage.warning('请选择模板')
    return
  }

  createDialog.busy = true
  try {
    const created = await elnApi.records.create({
      templateId: createDialog.templateId,
      project: store.currentProject,
      check: store.currentCheck,
      title: createDialog.title || undefined,
    })

    createDialog.visible = false
    ElMessage.success(`记录已创建：${created.recordNo}`)
    navigate('/record', { query: { id: created.id } })
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '创建失败')
  } finally {
    createDialog.busy = false
  }
}

function openRecord(row) {
  navigate('/record', { query: { id: row.id } })
}

// 工作台常驻（v-show），登录页也会挂载：未登录时不要发请求，
// 否则会弹一串 401 提示；登录完成后再拉。
onMounted(() => {
  if (auth.authenticated) load()
})

watch(
  () => auth.authenticated,
  (ok) => {
    if (ok) load()
  },
)

watch(
  () => [store.currentProject, store.currentCheck],
  () => {
    filters.page = 1
    load()
  },
)

watch(
  () => filters.status,
  () => {
    filters.page = 1
    load()
  },
)

// 顶栏搜索框 → 这里重新拉列表（搜索框在 App.vue，只有 store 能串起来）
watch(
  () => store.keyword,
  () => {
    filters.page = 1
    load()
  },
)

// 工作台组件常驻，从别的页面返回时不会重新挂载：
// 先显示已有内容（若有缓存则零等待），再静默刷新一次。
watch(
  () => current.path,
  (path) => {
    if (path === '/') load({ silent: true })
  },
)
</script>

<template>
  <div class="workspace">
    <div class="page-head">
      <div>
        <h1 class="page-head__title">实验记录</h1>
        <p class="page-head__sub">在线模板 · 填写记录 · 从 PDF 报告自动带入数据</p>
      </div>

      <div class="page-head__actions">
        <!-- 导入菜单用 popover + 普通按钮：下拉命令在部分环境里点不动，
             按钮直接绑方法，行为可预测；分组标题也让"示例"归属一目了然 -->
        <el-popover trigger="click" placement="bottom-end" :width="200" popper-class="import-menu-popper">
          <template #reference>
            <el-button>
              导入<el-icon class="el-icon--right"><ArrowDown /></el-icon>
            </el-button>
          </template>

          <div class="import-menu">
            <button type="button" class="import-menu__item" @click="panelProjects?.open()">
              导入项目
            </button>
            <button type="button" class="import-menu__item" @click="panelChecks?.open()">
              导入检项
            </button>

            <div class="import-menu__divider" />
            <p class="import-menu__group">导入示例</p>

            <button type="button" class="import-menu__item" @click="downloadSample('projects')">
              项目示例
            </button>
            <button type="button" class="import-menu__item" @click="downloadSample('checks')">
              检项示例
            </button>
          </div>
        </el-popover>

        <ImportPanel ref="panelProjects" kind="projects" hide-trigger :show-sample="false" @done="afterImport" />
        <ImportPanel ref="panelChecks" kind="checks" hide-trigger :show-sample="false" @done="afterImport" />
        <el-button type="primary" :disabled="scopeEmpty || scopeNoCheck" @click="openCreate">
          <el-icon><Plus /></el-icon>&nbsp;新建记录
        </el-button>
      </div>
    </div>

    <div class="workspace-body">
      <aside class="workspace-aside ot-panel">
        <ProjectTree />
      </aside>

      <main class="workspace-main ot-panel">
        <div class="list-toolbar">
          <div class="scope-bar" :class="{ 'is-empty': scopeEmpty }">
            <el-icon><FolderOpened /></el-icon>
            <template v-if="scopeEmpty">未选择目录</template>
            <template v-else>
              <span>{{ currentProjectLabel }}</span>
              <span class="scope-sep">/</span>
              <span v-if="store.currentCheck">{{ currentCheckLabel }}</span>
              <span v-else class="scope-tag">全部检项</span>
            </template>
          </div>

          <el-select v-model="filters.status" class="w-status">
            <el-option
              v-for="option in statusOptions"
              :key="option.value"
              :label="option.label"
              :value="option.value"
            />
          </el-select>

          <span class="ot-faint">共 {{ total }} 条</span>
          <span v-if="scopeNoCheck && !scopeEmpty" class="ot-faint">（当前为整个项目，含全部检项）</span>

          <el-button
            v-if="selectedRows.length"
            class="bulk-delete"
            type="danger"
            plain
            size="small"
            :loading="bulkDeleting"
            @click="removeSelected"
          >
            删除所选（{{ selectedRows.length }}）
          </el-button>
        </div>

        <div v-loading="loading" class="list-body">
          <el-table
            ref="tableRef"
            :data="rows"
            border
            size="small"
            row-key="id"
            @row-click="openRecord"
            @selection-change="onSelectionChange"
          >
            <el-table-column type="selection" width="42" />
            <el-table-column prop="recordNo" label="记录号" width="238">
              <template #default="{ row }">
                <el-link type="primary" class="ot-mono record-no">{{ row.recordNo }}</el-link>
              </template>
            </el-table-column>

            <el-table-column prop="title" label="标题" width="240" show-overflow-tooltip />

            <el-table-column prop="templateName" label="模板" width="170" show-overflow-tooltip>
              <template #default="{ row }">
                {{ row.templateName }}
                <span class="ot-faint">v{{ row.templateVersion }}</span>
              </template>
            </el-table-column>

            <el-table-column prop="check" label="检项" width="88">
              <template #default="{ row }">{{ row.checkDisplay || row.check || '—' }}</template>
            </el-table-column>

            <el-table-column prop="status" label="状态" width="88" align="center">
              <template #default="{ row }">
                <el-tag :type="statusTagType(row.status)" size="small" effect="plain">
                  {{ statusText(row.status) }}
                </el-tag>
              </template>
            </el-table-column>

            <el-table-column prop="createdBy" label="创建人" width="90">
              <template #default="{ row }">{{ row.createdBy || '匿名' }}</template>
            </el-table-column>

            <el-table-column prop="createdAt" label="创建时间" width="140">
              <template #default="{ row }">{{ formatTime(row.createdAt) }}</template>
            </el-table-column>

            <el-table-column prop="fileCount" label="附件" width="60" align="center" />


            <template #empty>
              <div class="empty-state">
                <el-icon :size="26"><Notebook /></el-icon>
                <p class="empty-state__title">该范围下还没有记录</p>
                <p class="empty-state__hint">
                  {{ scopeEmpty ? '先在左侧选择项目 / 检项' : '点右上角「新建记录」开始填写' }}
                </p>
              </div>
            </template>
          </el-table>
        </div>

        <div class="list-foot">
          <el-pagination
            v-model:current-page="filters.page"
            v-model:page-size="filters.pageSize"
            :total="total"
            :page-sizes="[20, 50, 100]"
            layout="sizes, prev, pager, next"
            @current-change="load"
            @size-change="load"
          />
        </div>
      </main>
    </div>

    <el-dialog v-model="createDialog.visible" title="新建记录" width="500px">
      <el-form label-width="90px" @submit.prevent>
        <el-form-item label="项目 / 检项">
          <el-input :model-value="`${store.currentProject} / ${store.currentCheck}`" disabled />
        </el-form-item>

        <el-form-item label="模板" required>
          <el-select v-model="createDialog.templateId" placeholder="选择记录模板" class="w-full">
            <el-option
              v-for="template in eligibleTemplates"
              :key="template.id"
              :label="`${template.scope === 'Project' ? '本项目' : '平台'} · ${template.name}`"
              :value="template.id"
            >
              <el-tag size="small" effect="plain" :type="template.scope === 'Project' ? 'primary' : 'success'" class="tpl-tag">
                {{ template.scope === 'Project' ? '本项目' : '平台' }}
              </el-tag>
              <span>{{ template.name }}</span>
              <span class="option-meta">{{ template.category || '未分类' }} · {{ template.fieldCount }} 字段</span>
            </el-option>
          </el-select>
          <p v-if="!eligibleTemplates.length" class="form-hint form-hint--warn">
            当前检项（{{ store.currentCheck }}）下没有可用模板：只允许「本项目 / 平台」下该检项的模板。
            请到
            <el-link type="primary" @click="navigate('/templates')">记录模板</el-link>
            对应文件夹建立。
          </p>
          <p v-else class="form-hint">
            只显示 本项目·本检项（{{ eligibleTemplates.filter((t) => t.scope === 'Project').length }}）与
            平台·本检项（{{ eligibleTemplates.filter((t) => t.scope !== 'Project').length }}）的模板。
          </p>
        </el-form-item>

        <el-form-item label="标题">
          <el-input v-model="createDialog.title" placeholder="默认使用模板名" maxlength="200" />
        </el-form-item>
      </el-form>

      <template #footer>
        <el-button @click="createDialog.visible = false">取消</el-button>
        <el-button type="primary" :loading="createDialog.busy" @click="submitCreate">创建并填写</el-button>
      </template>
    </el-dialog>

  </div>
</template>

<style scoped>
.workspace {
  height: 100%;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.keyword {
  width: 250px;
}

.workspace-body {
  flex: 1;
  display: flex;
  gap: 14px;
  min-height: 0;
}

.workspace-aside {
  width: 316px;
  flex: none;
  overflow: hidden;
}

.workspace-main {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  overflow: hidden;
}

.record-no {
  white-space: nowrap;
}

.import-menu {
  display: flex;
  flex-direction: column;
}

.import-menu__item {
  border: 0;
  background: transparent;
  text-align: left;
  padding: 7px 10px;
  border-radius: 6px;
  font-size: 13px;
  color: var(--ot-text, #111827);
  cursor: pointer;
}

.import-menu__item:hover {
  background: var(--ot-fill-weak, #f3f4f6);
}

.import-menu__divider {
  height: 1px;
  background: var(--ot-border, #e5e7eb);
  margin: 6px 0;
}

.import-menu__group {
  margin: 2px 0 4px;
  padding: 0 10px;
  font-size: 12px;
  color: var(--ot-text-faint, #94a3b8);
}

.list-toolbar {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 10px 16px;
  border-bottom: 1px solid var(--ot-border-soft);
  flex: none;
}

.w-status {
  width: 130px;
}

.list-body {
  flex: 1;
  min-height: 0;
}

.list-foot {
  flex: none;
  display: flex;
  justify-content: flex-end;
  padding: 8px 16px;
}

:deep(.el-table__row) {
  cursor: pointer;
}

.empty-state {
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 6px;
  padding: 32px 0;
  color: var(--ot-text-faint);
}

.empty-state__title {
  margin: 0;
  font-size: 13px;
  font-weight: 600;
  color: var(--ot-text-muted);
}

.empty-state__hint {
  margin: 0;
  font-size: 12px;
}

.w-full {
  width: 100%;
}

.option-meta {
  float: right;
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

.form-hint {
  margin: 6px 0 0;
  font-size: 12px;
  color: var(--ot-text-faint);
}

.tpl-tag {
  margin-right: 6px;
}

.form-hint--warn {
  color: var(--ot-warning, #d97706);
}
</style>
