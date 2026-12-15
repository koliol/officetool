<script setup>
import { computed, onMounted, reactive, ref, watch } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { current, navigate } from '../router'
import { elnApi } from '../api'
import { useAuthStore } from '../auth'
import { useAppStore } from '../store'
import FormRenderer from '../components/eln/FormRenderer.vue'

/**
 * 表单设计器（在线创建 / 编辑模板）。
 *
 * 结构 = 分区 → 字段（→ 表格列）。左侧结构树 + 右侧属性面板 + 实时预览。
 *
 * 设计上刻意保守：不做拖拽排序（拖拽库又是一笔依赖），用上移/下移按钮代替 ——
 * 模板结构一年改不了几次，可读性比炫技重要。
 */
const auth = useAuthStore()
const store = useAppStore()

const templateId = computed(() => (current.query.id ? Number(current.query.id) : null))
const isEdit = computed(() => templateId.value !== null)

const meta = reactive({
  code: '', name: '', category: '', description: '', isEnabled: true,
  scope: 'Platform', projectId: null, checkCode: '',
})

/** 归属项目选项 */
const projectOptions = computed(() => (store.projects || []).map((p) => ({ value: p.id, label: p.displayName || p.name })))

/** 检项选项：项目模板只列该项目检项；平台模板列全部检项的并集 */
const checkOptions = computed(() => {
  const seen = new Map()
  const list = meta.scope === 'Project'
    ? ((store.projects || []).find((p) => p.id === meta.projectId)?.checks || [])
    : (store.projects || []).flatMap((p) => p.checks || [])
  for (const c of list) {
    if (c.name && !seen.has(c.name)) seen.set(c.name, c.displayName || c.name)
  }
  return [...seen.entries()].map(([value, label]) => ({ value, label: `${label}（${value}）` }))
})

// 只在用户手动切换时清联动值：不能放 watch —— 模板详情与项目树加载存在竞态，
// 项目树还没到时 watch 会把刚回填的检项判成"不存在"清掉（实测踩过）。
function onScopeChange(value) {
  if (value !== 'Project') {
    meta.projectId = null
  } else if (meta.checkCode && !checkOptions.value.some((o) => o.value === meta.checkCode)) {
    meta.checkCode = ''
  }
}

function onProjectChange() {
  if (meta.checkCode && !checkOptions.value.some((o) => o.value === meta.checkCode)) {
    meta.checkCode = ''
  }
}
const sections = ref([])
const version = ref(1)
const builtIn = ref(false)

const selected = reactive({ sectionIndex: -1, fieldIndex: -1, childIndex: -1 })
const saving = ref(false)
const loading = ref(false)
const showPreview = ref(true)
const previewData = ref({})

const FIELD_TYPES = [
  { value: 'text', label: '单行文本' },
  { value: 'textarea', label: '多行文本' },
  { value: 'number', label: '数字' },
  { value: 'date', label: '日期' },
  { value: 'datetime', label: '日期时间' },
  { value: 'select', label: '下拉选择' },
  { value: 'checkbox', label: '勾选' },
  { value: 'table', label: '表格' },
  { value: 'mixed', label: '混合块（文字中嵌控件）' },
]

const COLUMN_TYPES = ['text', 'textarea', 'number', 'date', 'select', 'checkbox']

const schema = computed(() => ({ sections: sections.value.map((s) => ({ ...s })) }))

const currentSection = computed(() => sections.value[selected.sectionIndex] ?? null)

/** 当前选中的「混合块」（选了内嵌控件时它才是父级；否则与 currentField 相同） */
const currentGroup = computed(() => {
  const field = currentSection.value?.fields[selected.fieldIndex] ?? null
  return field?.type === 'mixed' ? field : null
})

const currentField = computed(() => {
  const group = currentGroup.value
  if (!group) {
    return currentSection.value?.fields[selected.fieldIndex] ?? null
  }

  return selected.childIndex >= 0 ? (group.fields?.[selected.childIndex] ?? null) : group
})

async function load() {
  if (!isEdit.value) {
    // 新建：给一个最小的起始结构，用户不至于面对一张白纸
    sections.value = [
      { key: 'basic', title: '基本信息', fields: [{ key: 'sampleName', label: '样品名称', type: 'text', required: true }] },
    ]
    selected.sectionIndex = 0
    selected.fieldIndex = -1
    return
  }

  loading.value = true
  try {
    const template = await elnApi.templates.get(templateId.value)
    meta.code = template.code
    meta.name = template.name
    meta.category = template.category
    meta.description = template.description
    meta.isEnabled = template.isEnabled
    meta.scope = template.scope || 'Platform'
    meta.projectId = template.projectId ?? null
    meta.checkCode = template.checkCode || ''
    version.value = template.version
    builtIn.value = template.isBuiltIn
    sections.value = JSON.parse(JSON.stringify(template.schema?.sections ?? []))
  } catch (error) {
    ElMessage.error(error.friendlyMessage || '模板加载失败')
  } finally {
    loading.value = false
  }
}

function selectSection(index) {
  selected.sectionIndex = index
  selected.fieldIndex = -1
  selected.childIndex = -1
}

function selectField(sectionIndex, fieldIndex) {
  selected.sectionIndex = sectionIndex
  selected.fieldIndex = fieldIndex
  selected.childIndex = -1
}

/** 选中分组里的某个子字段（-1 = 选分组本身） */
function selectChild(childIndex) {
  selected.childIndex = childIndex
}

/** 结构树里点分组子字段：先定位到分组，再定位子字段 */
function pickChild(sectionIndex, fieldIndex, childIndex) {
  selectField(sectionIndex, fieldIndex)
  selected.childIndex = childIndex
}

function slugify(text, fallback) {
  const cleaned = String(text ?? '')
    .replace(/[^A-Za-z0-9_]/g, '')
    .replace(/^_+/, '')
    .slice(0, 40)

  return cleaned || fallback
}

function uniqueKey(base, owner, keyName = 'key') {
  const taken = new Set()
  const collect = (field) => {
    taken.add(String(field.key).toLowerCase())
    for (const child of field.fields ?? []) {
      collect(child)
    }
  }

  if (owner === 'sections') {
    sections.value.forEach((s) => taken.add(s.key.toLowerCase()))
  } else {
    // 字段 key 必须全模板唯一：分组里的子字段也在同一个命名空间
    sections.value.forEach((s) => s.fields.forEach(collect))
  }

  let key = base
  let index = 2
  while (taken.has(key.toLowerCase())) {
    key = `${base}_${index++}`
  }

  return key
}

function addSection() {
  const key = uniqueKey(`section_${sections.value.length + 1}`, 'sections')
  sections.value.push({ key, title: `新分区 ${sections.value.length + 1}`, fields: [] })
  selectSection(sections.value.length - 1)
}

function removeSection(index) {
  sections.value.splice(index, 1)
  selected.sectionIndex = -1
  selected.fieldIndex = -1
}

function moveSection(index, delta) {
  const target = index + delta
  if (target < 0 || target >= sections.value.length) {
    return
  }
  const [item] = sections.value.splice(index, 1)
  sections.value.splice(target, 0, item)
  selectSection(target)
}

function addField(section) {
  const field = newField()

  section.fields.push(field)
  selectField(sections.value.indexOf(section), section.fields.length - 1)
}

/** 新建字段的默认形态（顶层与分组子字段共用，保证两边一致） */
function newField(type = 'text', label = '新字段') {
  return {
    key: uniqueKey('field', 'fields'),
    label,
    type,
    required: false,
    placeholder: '',
    help: '',
    options: [],
    columns: [],
    fields: [],
    content: '',
    minRows: 0,
    maxLength: 0,
    rowLabels: [],
    computedRows: [],
  }
}

function removeField(section, index) {
  section.fields.splice(index, 1)
  selected.fieldIndex = -1
  selected.childIndex = -1
}

function moveField(section, index, delta) {
  const target = index + delta
  if (target < 0 || target >= section.fields.length) {
    return
  }
  const [item] = section.fields.splice(index, 1)
  section.fields.splice(target, 0, item)
  selected.fieldIndex = target
  selected.childIndex = -1
}

// ── 分组容器的子字段 ───────────────────────────────────────────────

function addChildField() {
  const group = currentGroup.value
  if (!group) {
    return
  }

  group.fields = group.fields ?? []

  const child = newField('select', '新控件')
  child.options = ['选项一', '选项二']
  group.fields.push(child)
  selected.childIndex = group.fields.length - 1

  // 新控件没有占位符就不会显示在文字里，直接补一个，省得用户漏
  insertPlaceholder(group, child)
}

/** 把 {{key}} 追加到混合块文字末尾（已存在则不重复加） */
function insertPlaceholder(container, child) {
  if (!container) {
    return
  }

  const token = `{{${child.key}}}`
  const content = String(container.content ?? '')

  if (content.includes(token)) {
    return
  }

  container.content = content
    ? `${content}${/\s$/.test(content) ? '' : ' '}${token}`
    : token
}

function removeChildField(index) {
  const group = currentGroup.value
  if (!group?.fields) {
    return
  }

  const [removed] = group.fields.splice(index, 1)

  // 占位符一起删掉，否则保存时会被校验拦下（"引用了不存在的控件"）
  if (removed?.key) {
    group.content = String(group.content ?? '').replace(
      new RegExp(`\\{\\{\\s*${removed.key}\\s*\\}\\}`, 'g'),
      '',
    )
  }

  selected.childIndex = group.fields.length === 0 ? -1 : Math.min(index, group.fields.length - 1)
}

function moveChildField(index, delta) {
  const group = currentGroup.value
  const target = index + delta
  if (!group?.fields || target < 0 || target >= group.fields.length) {
    return
  }

  const [item] = group.fields.splice(index, 1)
  group.fields.splice(target, 0, item)
  selected.childIndex = target
}

function onTypeChange(field, type) {
  field.type = type

  if (type === 'select') {
    field.multiple = Boolean(field.multiple)

    if (!Array.isArray(field.options) || field.options.length === 0) {
      field.options = ['选项一', '选项二']
    }

    // 选项编辑框是草稿模式（见下），切换类型后把草稿同步成当前值，
    // 否则旧草稿会在失焦时把刚生成的默认选项清掉
    syncOptionsDraft()
  }

  if (type === 'table' && (!Array.isArray(field.columns) || field.columns.length === 0)) {
    field.columns = [
      { key: 'col1', label: '列一', type: 'text' },
      { key: 'col2', label: '列二', type: 'number' },
    ]
    field.minRows = 1
  }

  // 混合块：内嵌控件默认给「一个下拉 + 一个勾选」，用户改类型即可
  if (type === 'mixed') {
    if (!Array.isArray(field.fields) || field.fields.length === 0) {
      field.fields = [
        { key: uniqueKey('choice', 'fields'), label: '选择', type: 'select', options: ['选项一', '选项二'], fields: [], columns: [] },
        { key: uniqueKey('flag', 'fields'), label: '勾选', type: 'checkbox', fields: [], columns: [] },
      ]
    }

    if (typeof field.content !== 'string' || field.content.trim() === '') {
      field.content = `此处示例：本次检验依据 {{${field.fields[0].key}}} 方法完成，结论 {{${field.fields[1]?.key ?? field.fields[0].key}}}。`
    }

    selected.childIndex = -1
  }
}

// ── 选项编辑（草稿模式）────────────────────────────────────────────
// 不能用"受控 + 实时 split/trim/filter"的写法：回车产生的空行会被立刻过滤掉，
// 行尾空格也会被 trim 吞掉 —— 表现为"回车打不出第二个选项、结尾没法敲空格"。
// 改成草稿字符串随意编辑，失焦（或保存）时才解析成选项数组。
const optionsDraft = ref('')

function syncOptionsDraft() {
  optionsDraft.value = (currentField.value?.options ?? []).join('\n')
}

function commitOptions() {
  const field = currentField.value
  if (!field || field.type !== 'select') {
    return
  }

  field.options = optionsDraft.value
    .split('\n')
    .map((s) => s.trim())
    .filter(Boolean)
}

// 选中字段变化（含保存后重新加载）时同步草稿
watch(currentField, (field) => {
  optionsDraft.value = (field?.options ?? []).join('\n')
})

function addColumn(field) {
  field.columns.push({ key: uniqueKey('col', 'fields'), label: '新列', type: 'text' })
}

function removeColumn(field, index) {
  field.columns.splice(index, 1)
}

/**
 * 列类型切到「下拉」时必须给选项 —— 之前只有字段级下拉有选项编辑框，
 * 列级下拉切过去是空 options，模板保存时被服务端以「列是下拉必须提供选项」拒绝，
 * 用户却找不到输入选项的地方（这是实测反馈的 BUG）。
 */
function onColumnTypeChange(field, column, type) {
  column.type = type

  if (type === 'select' && (!Array.isArray(column.options) || column.options.length === 0)) {
    column.options = ['选项一', '选项二']
  }

  syncColumnDraft(field, column)
}

// ── 表格列选项编辑（草稿模式，理由同字段选项）─────────────────────
const columnDrafts = reactive({})

function columnDraftKey(field, column) {
  return `${field.key}:${column.key}`
}

function columnDraftOf(field, column) {
  const key = columnDraftKey(field, column)
  if (!(key in columnDrafts)) {
    columnDrafts[key] = (column.options ?? []).join('\n')
  }

  return columnDrafts[key]
}

function setColumnDraft(field, column, value) {
  columnDrafts[columnDraftKey(field, column)] = value
}

function syncColumnDraft(field, column) {
  columnDrafts[columnDraftKey(field, column)] = (column.options ?? []).join('\n')
}

function commitColumnOptions(field, column) {
  column.options = String(columnDraftOf(field, column))
    .split('\n')
    .map((s) => s.trim())
    .filter(Boolean)
}

// ── 表格：固定行标签与自动计算行 ────────────────────────────────────
// 行标签同样是"草稿模式"：回车换行、行尾空格都要留住，
// 失焦/保存时才切分 —— 设计器里逐字符解析会让用户永远打不出第二行。

const rowLabelDrafts = reactive({})

function rowLabelDraftOf(field) {
  if (!(field.key in rowLabelDrafts)) {
    rowLabelDrafts[field.key] = (field.rowLabels ?? []).join('\n')
  }

  return rowLabelDrafts[field.key]
}

function setRowLabelDraft(field, value) {
  rowLabelDrafts[field.key] = value
}

function commitRowLabels(field) {
  const raw = rowLabelDrafts[field.key]
  if (raw === undefined) return

  field.rowLabels = String(raw)
    .split('\n')
    .map((line) => line.trim())
    .filter((line) => line.length > 0)
}

const COMPUTED_OPERATIONS = [
  { value: 'avg', label: '平均值' },
  { value: 'rsd', label: 'RSD(%)' },
  { value: 'sum', label: '合计' },
  { value: 'min', label: '最小值' },
  { value: 'max', label: '最大值' },
]

const ROUNDING_OPTIONS = [
  { value: 'none', label: '不修约' },
  { value: 'half-even', label: '四舍六入五成双' },
  { value: 'up', label: '单向：只进不舍 ↑' },
  { value: 'down', label: '单向：只舍不进 ↓' },
]

/** 一键加常用行：RSD 单向修约 = RSD + 只进不舍 + 2 位小数 */
const COMPUTED_PRESETS = [
  { label: '平均值', op: 'avg' },
  { label: 'RSD(%)', op: 'rsd', decimals: 2 },
  { label: 'RSD 单向修约(%)', op: 'rsd', decimals: 2, rounding: 'up' },
  { label: '合计', op: 'sum' },
  { label: '最小值', op: 'min' },
  { label: '最大值', op: 'max' },
]

function addComputed(field, preset) {
  field.computedRows = field.computedRows ?? []

  // columns 留空 = 对全部数值列计算，避免作者逐列维护（漏一列打印时看不出来）
  field.computedRows.push({
    label: preset.label,
    op: preset.op,
    columns: [],
    rounding: preset.rounding ?? 'none',
    decimals: preset.decimals ?? -1,
  })
}

function removeComputed(field, index) {
  field.computedRows ??= []
  field.computedRows.splice(index, 1)
}

function commitAllRowLabels() {
  for (const section of sections.value) {
    for (const field of section.fields ?? []) {
      if (field.type === 'table') commitRowLabels(field)
    }
  }
}

function clientValidate() {
  const errors = []
  const keys = new Set()

  if (!meta.name.trim()) {
    errors.push('模板名称不能为空。')
  }

  if (isEdit.value && !meta.code) {
    errors.push('模板编码缺失。')
  }

  if (!sections.value.length) {
    errors.push('至少需要一个分区。')
  }

  const checkField = (field, where) => {
    if (!field.key.trim() || !field.label.trim()) {
      errors.push(`${where}的 key / 名称不能为空。`)
    }

    if (keys.has(field.key.toLowerCase())) {
      errors.push(`字段 key 重复：${field.key}（必须全模板唯一）`)
    }
    keys.add(field.key.toLowerCase())

    if (field.type === 'select' && (!field.options || field.options.length === 0)) {
      errors.push(`字段「${field.label}」是下拉，必须配置选项。`)
    }

    if (field.type === 'mixed') {
      if (!field.fields || field.fields.length === 0) {
        errors.push(`混合块「${field.label}」至少需要一个内嵌控件。`)
      }

      for (const child of field.fields ?? []) {
        checkField(child, `混合块「${field.label}」的内嵌控件`)
      }

      // 占位符必须都指向已定义的控件，否则填写时那个控件不会出现在文字里
      const keys = new Set((field.fields ?? []).map((c) => String(c.key).toLowerCase()))
      const referenced = new Set()
      const pattern = /\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}/g
      let match
      while ((match = pattern.exec(String(field.content ?? ''))) !== null) {
        referenced.add(match[1].toLowerCase())
        if (!keys.has(match[1].toLowerCase())) {
          errors.push(`混合块「${field.label}」的文字里引用了不存在的控件：{{${match[1]}}}`)
        }
      }

      for (const key of keys) {
        if (!referenced.has(key)) {
          errors.push(`混合块「${field.label}」的控件「${key}」没有出现在文字里（请插入 {{${key}}}）`)
        }
      }
    }

    if (field.type === 'table') {
      if (!field.columns || field.columns.length === 0) {
        errors.push(`字段「${field.label}」是表格，必须配置列。`)
      } else {
        const columnKeys = new Set()
        for (const column of field.columns) {
          if (columnKeys.has(column.key.toLowerCase())) {
            errors.push(`字段「${field.label}」存在重复列 key：${column.key}`)
          }
          columnKeys.add(column.key.toLowerCase())

          if (column.type === 'select' && (!column.options || column.options.length === 0)) {
            errors.push(`字段「${field.label}」的列「${column.label}」是下拉，必须配置选项。`)
          }
        }
      }
    }
  }

  for (const [si, section] of sections.value.entries()) {
    if (!section.key.trim() || !section.title.trim()) {
      errors.push(`分区 ${si + 1} 的 key / 标题不能为空。`)
    }

    for (const [fi, field] of section.fields.entries()) {
      checkField(field, `分区「${section.title}」第 ${fi + 1} 个字段`)
    }
  }

  return errors
}

/** 把所有表格列的选项草稿落账（保存前调用，避免用户没失焦就丢内容） */
function commitAllColumnDrafts() {
  const walk = (field) => {
    if (field.type === 'table') {
      for (const column of field.columns ?? []) {
        if (column.type === 'select') {
          commitColumnOptions(field, column)
        }
      }
    }

    for (const child of field.fields ?? []) {
      walk(child)
    }
  }

  sections.value.forEach((s) => s.fields.forEach(walk))
}

async function save() {
  // 选项草稿框可能还停着未失焦的输入，先落账再校验
  commitOptions()
  commitAllColumnDrafts()
  commitAllRowLabels()

  const errors = clientValidate()

  if (errors.length) {
    ElMessage.error(errors[0])
    return
  }

  const payload = {
    code: isEdit.value ? meta.code : meta.code.trim(),
    name: meta.name.trim(),
    category: meta.category.trim(),
    description: meta.description.trim(),
    schema: { sections: sections.value },
    isEnabled: meta.isEnabled,
    scope: meta.scope,
    projectId: meta.scope === 'Project' ? meta.projectId : null,
    checkCode: meta.checkCode,
  }

  saving.value = true
  try {
    const saved = isEdit.value
      ? await elnApi.templates.update(templateId.value, payload)
      : await elnApi.templates.create(payload)

    if (!isEdit.value) {
      navigate('/template-editor', { query: { id: saved.id }, replace: true })
    } else {
      version.value = saved.version
      meta.code = saved.code
    }

    ElMessage.success(
      saved.version > version.value || !isEdit.value
        ? '已保存'
        : `已保存（结构变更，版本 → v${saved.version}）`,
    )
    version.value = saved.version
  } catch (error) {
    // 后端会指出具体哪一条不合法（如重复 key），比前端更权威
    ElMessage.error(error.friendlyMessage || '保存失败')
  } finally {
    saving.value = false
  }
}

onMounted(load)

watch(templateId, load)
</script>

<template>
  <div class="page designer-page">
    <div class="page-head">
      <div>
        <h1 class="page-head__title">
          {{ isEdit ? '编辑模板' : '新建模板' }}
          <el-tag v-if="isEdit" size="small" effect="plain">v{{ version }}</el-tag>
          <el-tag v-if="builtIn" size="small" type="warning" effect="plain">内置</el-tag>
        </h1>
        <p class="page-head__sub">
          结构保存进数据库并版本化；已创建的记录继续使用创建时的快照，不会跟着变。
        </p>
      </div>

      <div class="page-head__actions">
        <el-button @click="navigate('/templates')">返回记录模板</el-button>
        <el-button type="primary" :loading="saving" @click="save">保存</el-button>
      </div>
    </div>

    <div v-loading="loading" class="designer-body">
      <div class="designer-left">
        <div class="ot-panel meta-panel">
          <div class="ot-panel__head">
            <h3 class="ot-panel__title">基本信息</h3>
          </div>
          <div class="ot-panel__body meta-form">
            <el-form label-width="70px" size="small" @submit.prevent>
              <el-form-item label="编码">
                <el-input
                  v-model="meta.code"
                  :disabled="isEdit"
                  placeholder="大写字母开头，如 INSOLUBLE_PARTICLES"
                />
              </el-form-item>
              <el-form-item label="名称" required>
                <el-input v-model="meta.name" placeholder="如 不溶性微粒检查记录" />
              </el-form-item>
              <el-form-item label="分类">
                <el-input v-model="meta.category" placeholder="如 理化检验" />
              </el-form-item>
              <el-form-item label="归属">
                <el-radio-group v-model="meta.scope" size="small" @change="onScopeChange">
                  <el-radio-button value="Platform">平台</el-radio-button>
                  <el-radio-button value="Project">项目</el-radio-button>
                </el-radio-group>
              </el-form-item>
              <el-form-item v-if="meta.scope === 'Project'" label="项目" required>
                <el-select v-model="meta.projectId" filterable placeholder="选择项目" class="w-full" @change="onProjectChange">
                  <el-option v-for="p in projectOptions" :key="p.value" :label="p.label" :value="p.value" />
                </el-select>
              </el-form-item>
              <el-form-item label="检项" required>
                <el-select v-model="meta.checkCode" filterable placeholder="选择检项" class="w-full">
                  <el-option v-for="c in checkOptions" :key="c.value" :label="c.label" :value="c.value" />
                </el-select>
              </el-form-item>
              <el-form-item label="说明">
                <el-input v-model="meta.description" type="textarea" :rows="2" />
              </el-form-item>
            </el-form>
          </div>
        </div>

        <div class="ot-panel structure-panel">
          <div class="ot-panel__head">
            <h3 class="ot-panel__title">结构</h3>
            <el-button size="small" type="primary" plain @click="addSection">
              <el-icon><Plus /></el-icon>&nbsp;加分区
            </el-button>
          </div>

          <div class="ot-panel__body structure-body">
            <div v-for="(section, si) in sections" :key="section.key" class="structure-section">
              <div class="section-row" :class="{ 'is-selected': selected.sectionIndex === si && selected.fieldIndex < 0 }">
                <el-icon><Folder /></el-icon>
                <el-input v-model="section.title" size="small" class="section-title-input" />
                <span class="ot-mono ot-faint key-chip">{{ section.key }}</span>
                <span class="row-actions">
                  <el-button link size="small" @click="moveSection(si, -1)">↑</el-button>
                  <el-button link size="small" @click="moveSection(si, 1)">↓</el-button>
                  <el-button link type="danger" size="small" @click="removeSection(si)">删</el-button>
                </span>
              </div>

              <div class="field-list">
                <!-- 用 template v-for 同时包住「字段行」和「分组的子字段列表」：
                     子字段块必须在 v-for 作用域内，否则 field 会编译成 _ctx.field（undefined），
                     整个设计器渲染直接崩掉（实测踩过）。 -->
                <template v-for="(field, fi) in section.fields" :key="field.key">
                  <div
                    class="field-row"
                    :class="{ 'is-selected': selected.sectionIndex === si && selected.fieldIndex === fi }"
                    @click="selectField(si, fi)"
                  >
                    <span class="field-type-chip">{{ field.type }}</span>
                    <span class="field-label">{{ field.label }}</span>
                    <span v-if="field.required" class="required">*</span>
                    <span class="ot-mono ot-faint key-chip">{{ field.key }}</span>
                    <span v-if="field.type === 'mixed'" class="ot-faint key-chip">
                      {{ (field.fields || []).length }} 内嵌控件
                    </span>
                    <span class="row-actions" @click.stop>
                      <el-button link size="small" @click="moveField(section, fi, -1)">↑</el-button>
                      <el-button link size="small" @click="moveField(section, fi, 1)">↓</el-button>
                      <el-button link type="danger" size="small" @click="removeField(section, fi)">删</el-button>
                    </span>
                  </div>

                  <!-- 分组容器的子字段（缩进一层，可直接点选编辑） -->
                  <div v-if="field.type === 'mixed'" class="child-list">
                    <div
                      v-for="(child, ci) in field.fields || []"
                      :key="child.key"
                      class="field-row child-row"
                      :class="{
                        'is-selected':
                          selected.sectionIndex === si &&
                          selected.fieldIndex === fi &&
                          selected.childIndex === ci,
                      }"
                      @click.stop="pickChild(si, fi, ci)"
                    >
                      <span class="field-type-chip">{{ child.type }}</span>
                      <span class="field-label">{{ child.label }}</span>
                      <span v-if="child.required" class="required">*</span>
                      <span class="ot-mono ot-faint key-chip">{{ child.key }}</span>
                      <span class="row-actions" @click.stop>
                        <el-button
                          link
                          size="small"
                          @click="pickChild(si, fi, ci); moveChildField(ci, -1)"
                        >↑</el-button>
                        <el-button
                          link
                          size="small"
                          @click="pickChild(si, fi, ci); moveChildField(ci, 1)"
                        >↓</el-button>
                        <el-button link type="danger" size="small" @click="removeChildField(ci)">删</el-button>
                      </span>
                    </div>

                    <el-button
                      size="small"
                      text
                      type="primary"
                      class="add-field"
                      @click.stop="selectField(si, fi); addChildField()"
                    >
                      + 加控件
                    </el-button>
                  </div>
                </template>

                <el-button
                  size="small"
                  text
                  type="primary"
                  class="add-field"
                  @click="addField(section)"
                >
                  + 加字段
                </el-button>
              </div>
            </div>
          </div>
        </div>
      </div>

      <div class="designer-right">
        <div class="ot-panel props-panel">
          <div class="ot-panel__head">
            <h3 class="ot-panel__title">字段属性</h3>
          </div>

          <div class="ot-panel__body props-body">
            <p v-if="!currentField" class="empty-tip">在左侧选择一个字段进行编辑</p>

            <el-form v-else label-width="76px" size="small" @submit.prevent>
              <el-form-item label="key">
                <el-input v-model="currentField.key" />
              </el-form-item>
              <el-form-item label="名称" required>
                <el-input v-model="currentField.label" />
              </el-form-item>
              <el-form-item label="类型">
                <el-select :model-value="currentField.type" @update:model-value="(v) => onTypeChange(currentField, v)">
                  <el-option v-for="t in FIELD_TYPES" :key="t.value" :label="t.label" :value="t.value" />
                </el-select>
              </el-form-item>
              <el-form-item label="必填">
                <el-switch v-model="currentField.required" />
              </el-form-item>

              <template v-if="currentField.type === 'text' || currentField.type === 'textarea'">
                <el-form-item label="占位">
                  <el-input v-model="currentField.placeholder" />
                </el-form-item>
                <el-form-item label="长度上限">
                  <el-input-number v-model="currentField.maxLength" :min="0" :max="4000" :controls="false" class="w-full" />
                </el-form-item>
              </template>

              <template v-if="currentField.type === 'select'">
                <el-form-item label="多选">
                  <el-switch
                    :model-value="Boolean(currentField.multiple)"
                    @update:model-value="(v) => (currentField.multiple = v)"
                  />
                  <span class="field-hint">开启后填写时可选中多个选项</span>
                </el-form-item>
                <el-form-item label="选项">
                  <el-input
                    v-model="optionsDraft"
                    type="textarea"
                    :rows="4"
                    placeholder="每行一个选项；回车换行写下一项，允许空格"
                  />
                </el-form-item>
              </template>

              <template v-if="currentField.type === 'mixed'">
                <el-form-item label="说明文字">
                  <el-input
                    v-model="currentField.content"
                    type="textarea"
                    :rows="6"
                    placeholder="在这里写文字，用 {{控件key}} 把控件插进句子里"
                  />
                </el-form-item>

                <el-form-item label="内嵌控件">
                  <div class="child-editor">
                    <p class="child-hint">
                      点「插入」把 {{key}} 追加到文字里；填写时那个位置直接显示成控件。
                      控件值写在记录顶层，可放文本、数字、日期、下拉（含多选）、勾选、表格，不能再嵌套混合块。
                    </p>

                    <div
                      v-for="(child, ci) in currentField.fields || []"
                      :key="child.key"
                      class="child-row"
                      :class="{ 'is-selected': selected.childIndex === ci }"
                      @click="selectChild(ci)"
                    >
                      <span class="field-type-chip">{{ child.type }}</span>
                      <span class="child-label">{{ child.label }}</span>
                      <span class="ot-mono ot-faint key-chip">{{ child.key }}</span>
                      <span class="row-actions" @click.stop>
                        <el-button link type="primary" size="small" @click="insertPlaceholder(currentField, child)">
                          插入
                        </el-button>
                        <el-button link size="small" @click="selectChild(ci); moveChildField(ci, -1)">↑</el-button>
                        <el-button link size="small" @click="selectChild(ci); moveChildField(ci, 1)">↓</el-button>
                        <el-button link type="danger" size="small" @click="removeChildField(ci)">删</el-button>
                      </span>
                    </div>

                    <el-button size="small" text type="primary" @click="addChildField">
                      + 加控件
                    </el-button>
                  </div>
                </el-form-item>
              </template>

              <template v-if="currentField.type === 'table'">
                <el-form-item label="固定行（每行一个标签）">
                  <el-input
                    :model-value="rowLabelDraftOf(currentField)"
                    type="textarea"
                    :rows="6"
                    placeholder="如：1 / 2 / 3 / 平均值 / RSD(%)"
                    @update:model-value="(v) => setRowLabelDraft(currentField, v)"
                    @blur="commitRowLabels(currentField)"
                  />
                  <span class="field-hint">
                    当前 {{ (currentField.rowLabels || []).length }} 行；留空表示自由行表格（填写时可自己加行）
                  </span>
                </el-form-item>

                <el-form-item v-if="!(currentField.rowLabels || []).length" label="最小行数">
                  <el-input-number v-model="currentField.minRows" :min="0" :max="50" :controls="false" class="w-full" />
                </el-form-item>

                <el-form-item label="自动计算行">
                  <div class="computed-editor">
                    <div class="computed-presets">
                      <el-button
                        v-for="preset in COMPUTED_PRESETS"
                        :key="preset.label"
                        size="small"
                        text
                        type="primary"
                        @click="addComputed(currentField, preset)"
                      >
                        + {{ preset.label }}
                      </el-button>
                    </div>

                    <div
                      v-for="(row, ri) in currentField.computedRows || []"
                      :key="ri"
                      class="computed-row"
                    >
                      <el-input v-model="row.label" size="small" class="computed-label" placeholder="行名" />

                      <el-select v-model="row.op" size="small" class="computed-op">
                        <el-option
                          v-for="op in COMPUTED_OPERATIONS"
                          :key="op.value"
                          :label="op.label"
                          :value="op.value"
                        />
                      </el-select>

                      <el-select v-model="row.rounding" size="small" class="computed-rounding">
                        <el-option
                          v-for="mode in ROUNDING_OPTIONS"
                          :key="mode.value"
                          :label="mode.label"
                          :value="mode.value"
                        />
                      </el-select>

                      <el-input-number
                        v-model="row.decimals"
                        size="small"
                        :min="-1"
                        :max="6"
                        :controls="false"
                        class="computed-decimals"
                      />

                      <el-button link type="danger" size="small" @click="removeComputed(currentField, ri)">
                        删
                      </el-button>
                    </div>

                    <p class="field-hint">
                      对全部数值列计算，只用于展示与打印，不写入记录数据（改了明细会自动重算）。
                      「小数位」填 -1 表示按原值输出；单向修约只向一个方向取，不做四舍五入。
                    </p>
                  </div>
                </el-form-item>

                <el-form-item label="表格列">
                  <div class="column-editor">
                    <div v-for="(column, ci) in currentField.columns" :key="ci" class="column-block">
                      <div class="column-row">
                        <el-input v-model="column.key" placeholder="key" size="small" class="col-key" />
                        <el-input v-model="column.label" placeholder="列名" size="small" class="col-label" />
                        <el-select
                          :model-value="column.type"
                          size="small"
                          class="col-type"
                          @update:model-value="(v) => onColumnTypeChange(currentField, column, v)"
                        >
                          <el-option v-for="t in COLUMN_TYPES" :key="t" :label="t" :value="t" />
                        </el-select>
                        <el-input v-model="column.group" placeholder="表头分组（可空）" size="small" class="col-group" />
                        <el-button link type="danger" size="small" @click="removeColumn(currentField, ci)">
                          删
                        </el-button>
                      </div>

                      <div v-if="column.type === 'select'" class="column-options">
                        <el-input
                          :model-value="columnDraftOf(currentField, column)"
                          type="textarea"
                          :rows="3"
                          size="small"
                          placeholder="每行一个选项；回车换行写下一项，允许空格"
                          @update:model-value="(v) => setColumnDraft(currentField, column, v)"
                          @blur="commitColumnOptions(currentField, column)"
                        />
                        <span class="field-hint">
                          当前 {{ (column.options || []).length }} 个选项（失焦后生效）
                        </span>
                      </div>
                    </div>
                    <el-button size="small" text type="primary" @click="addColumn(currentField)">+ 加列</el-button>
                  </div>
                </el-form-item>
              </template>

              <el-form-item label="帮助文字">
                <el-input v-model="currentField.help" type="textarea" :rows="2" />
              </el-form-item>
            </el-form>
          </div>
        </div>

        <div class="ot-panel preview-panel">
          <div class="ot-panel__head">
            <h3 class="ot-panel__title">实时预览</h3>
            <el-button link size="small" @click="showPreview = !showPreview">
              {{ showPreview ? '收起' : '展开' }}
            </el-button>
          </div>

          <div v-show="showPreview" class="ot-panel__body preview-body">
            <FormRenderer v-model="previewData" :schema="schema" />
          </div>
        </div>
      </div>
    </div>
  </div>
</template>

<style scoped>
.designer-page {
  height: 100%;
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.designer-body {
  flex: 1;
  min-height: 0;
  display: flex;
  gap: 14px;
}

.designer-left {
  width: 380px;
  flex: none;
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 0;
}

.meta-panel {
  flex: none;
}

.structure-panel {
  flex: 1;
  min-height: 0;
}

.structure-body {
  overflow: auto;
}

.designer-right {
  flex: 1;
  min-width: 0;
  display: flex;
  flex-direction: column;
  gap: 12px;
  min-height: 0;
}

.props-panel {
  flex: none;
  max-height: 55%;
  display: flex;
  flex-direction: column;
}

.props-body {
  overflow: auto;
}

.preview-panel {
  flex: 1;
  min-height: 0;
  display: flex;
  flex-direction: column;
}

.preview-body {
  overflow: auto;
}

.structure-section {
  margin-bottom: 12px;
}

.section-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 4px 6px;
  border-radius: 6px;
}

.section-row.is-selected {
  background: var(--ot-primary-soft);
}

.section-title-input {
  width: 140px;
}

.key-chip {
  font-size: 10.5px;
}

.row-actions {
  margin-left: auto;
  display: inline-flex;
  gap: 2px;
  flex: none;
}

.field-list {
  margin: 4px 0 0 18px;
  border-left: 1px solid var(--ot-border);
  padding-left: 8px;
}

.field-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 3px 6px;
  border-radius: 6px;
  cursor: pointer;
}

.field-row:hover {
  background: var(--ot-surface-2);
}

.field-row.is-selected {
  background: var(--ot-primary-soft);
}

.field-type-chip {
  flex: none;
  font-size: 10px;
  font-weight: 700;
  padding: 1px 5px;
  border-radius: 4px;
  background: var(--ot-surface-3);
  color: var(--ot-text-muted);
}

.field-label {
  font-size: 12.5px;
  color: var(--ot-text);
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
}

.required {
  color: var(--el-color-danger);
}

.add-field {
  margin-top: 2px;
}

.column-editor {
  width: 100%;
}

.column-row {
  display: flex;
  gap: 6px;
  margin-bottom: 4px;
}

.col-key {
  width: 110px;
}

.col-label {
  flex: 1;
}

.col-type {
  width: 100px;
}

.col-group {
  width: 120px;
}

.computed-editor {
  display: flex;
  flex-direction: column;
  gap: 6px;
  width: 100%;
}

.computed-presets {
  display: flex;
  flex-wrap: wrap;
  gap: 2px;
}

.computed-row {
  display: flex;
  align-items: center;
  gap: 6px;
}

.computed-label {
  width: 150px;
}

.computed-op {
  width: 110px;
}

.computed-rounding {
  width: 165px;
}

.computed-decimals {
  width: 76px;
}

.computed-editor .field-hint {
  margin: 0;
}

.w-full {
  width: 100%;
}

.field-hint {
  margin-left: 10px;
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

/* 分组容器：结构树里的子字段缩进 + 属性面板里的子字段列表 */
.child-list {
  margin: 2px 0 6px 22px;
  padding-left: 8px;
  border-left: 2px solid var(--ot-primary-soft);
}

.child-row {
  display: flex;
  align-items: center;
  gap: 6px;
  padding: 2px 6px;
  border-radius: 6px;
  cursor: pointer;
}

.child-row:hover {
  background: var(--ot-surface-2);
}

.child-row.is-selected {
  background: var(--ot-primary-soft);
}

.child-editor {
  width: 100%;
}

.child-hint {
  margin: 0 0 6px;
  font-size: 11.5px;
  line-height: 1.6;
  color: var(--ot-text-faint);
}

.child-label {
  font-size: 12.5px;
  color: var(--ot-text);
}

.column-block {
  margin-bottom: 8px;
  padding-bottom: 6px;
  border-bottom: 1px dashed var(--ot-border);
}

.column-options {
  margin-top: 4px;
}
</style>
