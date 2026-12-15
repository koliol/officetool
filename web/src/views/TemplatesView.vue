<script setup>
import { computed, onMounted, reactive, ref } from 'vue'
import ImportPanel from '../components/eln/ImportPanel.vue'
import { entityTrashApi } from '../api'
import { ElMessage, ElMessageBox } from 'element-plus'
import { navigate } from '../router'
import { elnApi } from '../api'
import { useAuthStore } from '../auth'
import { useAppStore } from '../store'
import { formatTime } from '../ui/format'
import FormRenderer from '../components/eln/FormRenderer.vue'

/**
 * 模板库。
 *
 * 模板按「归属 → 检项」分文件夹：
 *   平台 / 检项（各项目可用）
 *   项目 / 检项（仅该项目可用）
 * 新建记录只允许调用 本项目·本检项 + 平台·本检项 的模板。
 */
const auth = useAuthStore()
const store = useAppStore()

const rows = ref([])
const loading = ref(false)
const keyword = ref('')
const activeNode = ref('all')

const canMaintain = computed(
  () => !auth.authEnabled || auth.isSystemAdmin || auth.canAnyRuleManage,
)

const preview = reactive({ visible: false, template: null })

async function load() {
  loading.value = true
  try {
    // 列表一次拉全：目录树与过滤都在前端做（模板量级只有几十）
    rows.value = await elnApi.templates.list({ includeDisabled: canMaintain.value })
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '模板加载失败')
  } finally {
    loading.value = false
  }
}

/** 检项编码 → 中文名（从项目树里的检项定义汇总，取不到时回退编码） */
const checkLabelMap = computed(() => {
  const map = {}
  for (const p of store.projects || []) {
    for (const c of p.checks || []) {
      if (c.name && !map[c.name]) map[c.name] = c.displayName || c.name
    }
  }
  return map
})

function checkLabel(code) {
  return checkLabelMap.value[code] || code || '未归类'
}

/** 模板目录树：全部 / 平台 / 项目 */
const treeData = computed(() => {
  const platform = new Map()
  const projects = new Map()

  for (const r of rows.value) {
    const check = r.checkCode || ''
    if (r.scope === 'Project' && r.projectId) {
      if (!projects.has(r.projectId)) {
        projects.set(r.projectId, {
          id: r.projectId,
          name: r.projectName || `项目#${r.projectId}`,
          checks: new Map(),
        })
      }
      const p = projects.get(r.projectId)
      p.checks.set(check, (p.checks.get(check) || 0) + 1)
    } else {
      platform.set(check, (platform.get(check) || 0) + 1)
    }
  }

  const platformChildren = [...platform.entries()]
    .sort((a, b) => checkLabel(a[0]).localeCompare(checkLabel(b[0]), 'zh'))
    .map(([code, count]) => ({
      id: `platform|${code}`,
      label: code ? checkLabel(code) : '未归类',
      code,
      count,
    }))

  const projectChildren = [...projects.values()]
    .sort((a, b) => a.name.localeCompare(b.name))
    .map((p) => ({
      id: `proj:${p.id}`,
      label: p.name,
      count: [...p.checks.values()].reduce((a, b) => a + b, 0),
      children: [...p.checks.entries()]
        .sort((a, b) => checkLabel(a[0]).localeCompare(checkLabel(b[0]), 'zh'))
        .map(([code, count]) => ({
          id: `proj:${p.id}|${code}`,
          label: code ? checkLabel(code) : '未归类',
          code,
          count,
        })),
    }))

  return [
    { id: 'all', label: '全部模板', count: rows.value.length, children: [] },
    { id: 'platform', label: '平台', count: [...platform.values()].reduce((a, b) => a + b, 0), children: platformChildren },
    { id: 'projects', label: '项目', count: projectChildren.reduce((a, b) => a + b.count, 0), children: projectChildren },
  ]
})

function nodeMatches(row) {
  const id = activeNode.value
  if (id === 'all') return true

  const [scopePart, checkPart] = id.split('|')

  if (scopePart === 'platform') {
    if (row.scope === 'Project') return false
    return checkPart === undefined ? true : (row.checkCode || '') === checkPart
  }
  if (scopePart === 'projects') return row.scope === 'Project'
  if (scopePart.startsWith('proj:')) {
    const pid = Number(scopePart.slice(5))
    if (row.scope !== 'Project' || row.projectId !== pid) return false
    return checkPart === undefined ? true : (row.checkCode || '') === checkPart
  }
  return true
}

const visibleRows = computed(() => {
  const kw = keyword.value.trim().toLowerCase()
  return rows.value.filter((r) => {
    if (!nodeMatches(r)) return false
    if (!kw) return true
    return (
      (r.name || '').toLowerCase().includes(kw) ||
      (r.code || '').toLowerCase().includes(kw) ||
      (r.description || '').toLowerCase().includes(kw)
    )
  })
})

const activeTitle = computed(() => {
  const id = activeNode.value
  if (id === 'all') return '全部模板'
  const [scopePart, checkPart] = id.split('|')
  if (scopePart === 'platform') return checkPart === undefined ? '平台' : `平台 / ${checkLabel(checkPart)}`
  if (scopePart === 'projects') return '项目'
  const pid = Number(scopePart.slice(5))
  const p = treeData.value[2].children.find((x) => x.id === `proj:${pid}`)
  const name = p?.label || `项目#${pid}`
  return checkPart === undefined ? `项目 / ${name}` : `项目 / ${name} / ${checkLabel(checkPart)}`
})

function onNodeClick(data) {
  activeNode.value = data.id
}

async function openPreview(row) {
  try {
    preview.template = await elnApi.templates.get(row.id)
    preview.visible = true
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '模板加载失败')
  }
}

async function removeTemplate(row) {
  try {
    await ElMessageBox.confirm(
      `删除后 30 天内可从回收站恢复：${row.name}。确定吗？`,
      '删除模板',
      { type: 'warning' },
    )
  } catch {
    return
  }

  try {
    await entityTrashApi.move('template', row.id)
    ElMessage.success('已移入回收站')
    await load()
  } catch (error) {
    ElMessage.error(error?.message || '删除失败')
  }
}

function openEditor(row) {
  navigate('/template-editor', row ? { query: { id: row.id } } : {})
}

async function toggleEnabled(row) {
  try {
    await elnApi.templates.setEnabled(row.id, !row.isEnabled)
    ElMessage.success(row.isEnabled ? '已停用' : '已启用')
    await load()
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '操作失败')
  }
}

async function copyTemplate(row) {
  let code = ''
  try {
    const result = await ElMessageBox.prompt(
      '新模板的编码（大写字母开头，字母/数字/下划线）：',
      `复制「${row.name}」`,
      {
        inputValue: `${row.code}_COPY`,
        confirmButtonText: '复制',
        cancelButtonText: '取消',
        inputValidator: (v) => (v && v.trim() ? true : '编码不能为空'),
      },
    )
    code = result.value.trim()
  } catch {
    return
  }

  try {
    const created = await elnApi.templates.copy(row.id, { code, name: `${row.name}（副本）` })
    ElMessage.success(`已复制为：${created.code}`)
    navigate('/template-editor', { query: { id: created.id } })
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '复制失败')
  }
}

onMounted(load)
</script>

<template>
  <div class="page templates-page">
    <div class="page-head">
      <div>
        <h1 class="page-head__title">记录模板</h1>
        <p class="page-head__sub">
          按「平台 / 项目 → 检项」分文件夹；新建记录只能调用 本项目·本检项 + 平台·本检项
        </p>
      </div>

      <div class="page-head__actions">
        <el-input
          v-model="keyword"
          placeholder="搜索名称 / 编码 / 描述"
          clearable
          class="keyword"
        >
          <template #prefix>
            <el-icon><Search /></el-icon>
          </template>
        </el-input>

        <ImportPanel v-if="canMaintain" kind="templates" label="导入模板" @done="load" />

        <el-button v-if="canMaintain" type="primary" @click="openEditor(null)">
          <el-icon><Plus /></el-icon>&nbsp;新建模板
        </el-button>
      </div>
    </div>

    <div class="templates-body">
      <aside class="ot-panel folder-panel">
        <div class="ot-panel__head">
          <h3 class="ot-panel__title">文件夹</h3>
        </div>
        <div class="folder-tree">
          <el-tree
            :data="treeData"
            :props="{ label: 'label', children: 'children' }"
            node-key="id"
            :current-node-key="activeNode"
            highlight-current
            default-expand-all
            :expand-on-click-node="false"
            @node-click="onNodeClick"
          >
            <template #default="{ data }">
              <span class="folder-node" :class="{ 'is-root': ['all', 'platform', 'projects'].includes(data.id) }">
                <el-icon class="folder-icon"><Folder /></el-icon>
                <span class="folder-label">{{ data.label }}</span>
                <span class="folder-count">{{ data.count ?? 0 }}</span>
              </span>
            </template>
          </el-tree>
        </div>
      </aside>

      <div v-loading="loading" class="ot-panel templates-panel">
        <div class="list-crumb">{{ activeTitle }} · {{ visibleRows.length }} 份</div>
        <el-table :data="visibleRows" size="default" height="100%">
          <el-table-column prop="code" label="编码" width="250">
            <template #default="{ row }">
              <span class="ot-mono">{{ row.code }}</span>
              <el-tag v-if="row.isBuiltIn" size="small" effect="plain" class="tag-gap">内置</el-tag>
            </template>
          </el-table-column>

          <el-table-column prop="name" label="名称" min-width="180" show-overflow-tooltip />

          <el-table-column label="归属" width="120">
            <template #default="{ row }">
              <el-tag v-if="row.scope === 'Project'" size="small" effect="plain">
                {{ row.projectName || `项目#${row.projectId}` }}
              </el-tag>
              <el-tag v-else size="small" type="success" effect="plain">平台</el-tag>
            </template>
          </el-table-column>

          <el-table-column label="检项" width="110">
            <template #default="{ row }">
              {{ checkLabel(row.checkCode) }}
            </template>
          </el-table-column>

          <el-table-column prop="category" label="分类" width="96">
            <template #default="{ row }">{{ row.category || '未分类' }}</template>
          </el-table-column>

          <el-table-column prop="version" label="版本" width="64" align="center">
            <template #default="{ row }">v{{ row.version }}</template>
          </el-table-column>

          <el-table-column prop="fieldCount" label="字段" width="60" align="center" />
          <el-table-column prop="recordCount" label="已有记录" width="84" align="center" />

          <el-table-column prop="isEnabled" label="状态" width="76" align="center">
            <template #default="{ row }">
              <el-tag :type="row.isEnabled ? 'success' : 'info'" size="small" effect="plain">
                {{ row.isEnabled ? '启用' : '停用' }}
              </el-tag>
            </template>
          </el-table-column>

          <el-table-column prop="updatedAt" label="最近修改" width="150">
            <template #default="{ row }">
              {{ formatTime(row.updatedAt) }}
              <span class="ot-faint">（{{ row.updatedBy || '匿名' }}）</span>
            </template>
          </el-table-column>

          <el-table-column label="操作" :width="canMaintain ? 320 : 90" fixed="right">
            <template #default="{ row }">
              <el-button link type="primary" size="small" @click="openPreview(row)">预览</el-button>

              <template v-if="canMaintain">
                <el-button link type="primary" size="small" @click="openEditor(row)">编辑</el-button>
                <el-button link size="small" @click="copyTemplate(row)">复制</el-button>
                <el-button link size="small" @click="toggleEnabled(row)">
                  {{ row.isEnabled ? '停用' : '启用' }}
                </el-button>
                <el-button
                  v-if="!row.isBuiltIn"
                  link
                  type="danger"
                  size="small"
                  @click="removeTemplate(row)"
                >
                  删除
                </el-button>
              </template>
            </template>
          </el-table-column>

          <template #empty>
            <div class="empty-state">
              <el-icon :size="26"><Files /></el-icon>
              <p class="empty-state__title">该文件夹下还没有模板</p>
              <p class="empty-state__hint" v-if="canMaintain">新建/编辑模板时选择归属（平台或项目）与检项</p>
            </div>
          </template>
        </el-table>
      </div>
    </div>

    <el-dialog v-model="preview.visible" :title="`预览：${preview.template?.name ?? ''}`" width="760px">
      <FormRenderer
        v-if="preview.template"
        :schema="preview.template.schema"
        :model-value="{}"
        disabled
      />
      <template #footer>
        <el-button @click="preview.visible = false">关闭</el-button>
      </template>
    </el-dialog>
  </div>
</template>

<style scoped>
.templates-page {
  height: 100%;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.keyword {
  width: 240px;
}

.templates-body {
  flex: 1;
  min-height: 0;
  display: flex;
  gap: 10px;
  padding: 0 14px 14px;
}

.folder-panel {
  width: 230px;
  flex: none;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.folder-tree {
  flex: 1;
  min-height: 0;
  overflow: auto;
  padding: 4px 6px 8px;
}

.folder-node {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  min-width: 0;
  width: 100%;
}

.folder-node.is-root {
  font-weight: 600;
}

.folder-icon {
  color: var(--ot-text-faint);
  flex: none;
}

.folder-label {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.folder-count {
  color: var(--ot-text-faint);
  font-size: 12px;
  font-variant-numeric: tabular-nums;
}

.templates-panel {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.list-crumb {
  padding: 8px 14px;
  font-size: 12px;
  color: var(--ot-text-muted);
  border-bottom: 1px solid var(--ot-border-light, #eef0f3);
}

.tag-gap {
  margin-left: 6px;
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
</style>
