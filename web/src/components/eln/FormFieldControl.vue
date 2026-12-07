<script setup>
/**
 * 单个字段的渲染单元（供 FormRenderer 与分组容器共用）。
 *
 * 为什么单独抽出来：分组容器（type=group）里要放"和外面一样的控件"，
 * 如果继续写在 FormRenderer 的模板里，就会变成一层复制粘贴的 v-if 山。
 * 抽成自引用组件后，容器内部直接递归渲染子字段，行为与顶层完全一致。
 *
 * 数据约定：**所有字段值都写在记录数据的顶层**（包括容器里的子字段），
 * 通过 `set(key, value)` 事件往上抛。容器不产生自己的嵌套对象 ——
 * 校验、提取、导出因此都不必认识"嵌套"这件事。
 */
import { computed } from 'vue'

const props = defineProps({
  field: { type: Object, required: true },
  data: { type: Object, default: () => ({}) },
  disabled: { type: Boolean, default: false },
  /** 内嵌控件（混合块里）：不显示标签/帮助，宽度按控件类型自适应 */
  inline: { type: Boolean, default: false },
})

const emit = defineEmits(['set'])

const DATE_FORMAT = 'YYYY-MM-DD'
const DATETIME_FORMAT = 'YYYY-MM-DDTHH:mm:ss'

/** 单行/多行文本与表格占满整行；其余控件两列并排 */
const isFull = computed(() =>
  ['text', 'textarea', 'table', 'mixed'].includes(props.field.type),
)

/**
 * 混合块的分段：content 里 {{key}} 处插入内嵌控件，其余是文字。
 * 没被任何占位符引用的控件排在最后（作者漏写占位符时不能把控件弄丢）。
 */
function mixedParts(field) {
  const children = field.fields ?? []
  const byKey = new Map(children.map((child) => [String(child.key).toLowerCase(), child]))
  const content = String(field.content ?? '')
  const parts = []
  const used = new Set()

  const pattern = /\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}/g
  let last = 0
  let match

  while ((match = pattern.exec(content)) !== null) {
    if (match.index > last) {
      parts.push({ kind: 'text', text: content.slice(last, match.index) })
    }

    const key = match[1].toLowerCase()
    const child = byKey.get(key)
    if (child) {
      parts.push({ kind: 'control', field: child })
      used.add(key)
    } else {
      // 占位符指向不存在的控件：原样显示，便于作者发现问题
      parts.push({ kind: 'text', text: match[0] })
    }

    last = match.index + match[0].length
  }

  if (last < content.length) {
    parts.push({ kind: 'text', text: content.slice(last) })
  }

  for (const child of children) {
    if (!used.has(String(child.key).toLowerCase())) {
      parts.push({ kind: 'control', field: child, loose: true })
    }
  }

  return parts
}

function valueOf(key, fallback = '') {
  const value = props.data?.[key]
  return value === undefined || value === null ? fallback : value
}

function set(key, value) {
  emit('set', key, value)
}

function rowsOf(key) {
  return Array.isArray(props.data?.[key]) ? props.data[key] : []
}

function setRows(key, rows) {
  set(key, rows)
}

function addRow() {
  const row = {}
  for (const column of props.field.columns) {
    row[column.key] = column.type === 'checkbox' ? false : ''
  }
  setRows(props.field.key, [...rowsOf(props.field.key), row])
}

function removeRow(index) {
  const rows = [...rowsOf(props.field.key)]
  rows.splice(index, 1)
  setRows(props.field.key, rows)
}

function setCell(index, columnKey, value) {
  const rows = [...rowsOf(props.field.key)]
  rows[index] = { ...rows[index], [columnKey]: value }
  setRows(props.field.key, rows)
}

/** 多选下拉的取值统一成数组（历史数据可能是单个字符串，包一层） */
function toList(value) {
  if (Array.isArray(value)) {
    return value
  }

  return value === '' || value === undefined || value === null ? [] : [value]
}

function dateValue(key) {
  const raw = valueOf(key)
  return raw ? String(raw) : ''
}

function onDateChange(key, withTime, value) {
  if (!value) {
    set(key, '')
    return
  }

  set(key, withTime ? value : String(value).slice(0, 10))
}
</script>

<template>
  <div class="ff" :class="{ 'is-full': isFull && !inline, 'is-inline': inline }">
    <label v-if="!inline" class="ff-label">
      {{ field.label }}
      <span v-if="field.required" class="ff-required">*</span>
    </label>

    <div class="ff-control">
      <el-input
        v-if="field.type === 'text'"
        :model-value="String(valueOf(field.key))"
        :placeholder="field.placeholder || ''"
        :disabled="disabled"
        :maxlength="field.maxLength || 500"
        @update:model-value="(v) => set(field.key, v)"
      />

      <el-input
        v-else-if="field.type === 'textarea'"
        :model-value="String(valueOf(field.key))"
        type="textarea"
        :rows="3"
        :placeholder="field.placeholder || ''"
        :disabled="disabled"
        :maxlength="field.maxLength || 2000"
        show-word-limit
        @update:model-value="(v) => set(field.key, v)"
      />

      <el-input-number
        v-else-if="field.type === 'number'"
        :model-value="valueOf(field.key) === '' ? undefined : Number(valueOf(field.key))"
        :disabled="disabled"
        :precision="2"
        :controls="false"
        class="w-full"
        @update:model-value="(v) => set(field.key, v === undefined ? '' : v)"
      />

      <el-date-picker
        v-else-if="field.type === 'date'"
        :model-value="dateValue(field.key)"
        type="date"
        :format="DATE_FORMAT"
        :value-format="DATE_FORMAT"
        :disabled="disabled"
        class="w-full"
        @update:model-value="(v) => onDateChange(field.key, false, v)"
      />

      <el-date-picker
        v-else-if="field.type === 'datetime'"
        :model-value="dateValue(field.key)"
        type="datetime"
        :format="DATETIME_FORMAT"
        :value-format="DATETIME_FORMAT"
        :disabled="disabled"
        class="w-full"
        @update:model-value="(v) => onDateChange(field.key, true, v)"
      />

      <el-select
        v-else-if="field.type === 'select'"
        :model-value="field.multiple ? toList(valueOf(field.key, [])) : String(valueOf(field.key))"
        :placeholder="'请选择'"
        :multiple="Boolean(field.multiple)"
        :collapse-tags="Boolean(field.multiple)"
        :collapse-tags-tooltip="Boolean(field.multiple)"
        :disabled="disabled"
        clearable
        class="w-full"
        @update:model-value="(v) => set(field.key, field.multiple ? (v ?? []) : (v ?? ''))"
      >
        <el-option v-for="option in field.options" :key="option" :label="option" :value="option" />
      </el-select>

      <el-checkbox
        v-else-if="field.type === 'checkbox'"
        :model-value="Boolean(valueOf(field.key, false))"
        :disabled="disabled"
        @update:model-value="(v) => set(field.key, v)"
      >
        是
      </el-checkbox>

      <!-- 混合块：文字里按 {{key}} 位置嵌入控件 -->
      <div v-else-if="field.type === 'mixed'" class="mixed-box">
        <div class="mixed-flow">
          <template v-for="(part, pi) in mixedParts(field)" :key="pi">
            <span v-if="part.kind === 'text'" class="mixed-text">{{ part.text }}</span>
            <span
              v-else
              class="mixed-ctl"
              :class="{ 'is-block': part.field.type === 'table', 'is-loose': part.loose }"
            >
              <span v-if="part.loose" class="loose-label">{{ part.field.label }}</span>
              <FormFieldControl
                :field="part.field"
                :data="data"
                :disabled="disabled"
                inline
                @set="(key, value) => set(key, value)"
              />
            </span>
          </template>
        </div>
      </div>

      <div v-else-if="field.type === 'group'" class="group-box">
        <div v-if="field.fields.length" class="group-fields">
          <FormFieldControl
            v-for="child in field.fields"
            :key="child.key"
            :field="child"
            :data="data"
            :disabled="disabled"
            @set="(key, value) => set(key, value)"
          />
        </div>
        <p v-else class="group-empty">（该分组还没有子字段）</p>
      </div>

      <div v-else-if="field.type === 'table'" class="table-field">
        <el-table :data="rowsOf(field.key)" border size="small" empty-text="暂无数据行">
          <el-table-column type="index" label="#" width="46" />

          <el-table-column
            v-for="column in field.columns"
            :key="column.key"
            :min-width="column.type === 'text' ? 140 : 120"
          >
            <template #header>
              {{ column.label }}
              <span v-if="column.unit" class="cell-unit">({{ column.unit }})</span>
            </template>

            <template #default="{ $index }">
              <el-input-number
                v-if="column.type === 'number'"
                :model-value="
                  rowsOf(field.key)[$index][column.key] === ''
                    ? undefined
                    : Number(rowsOf(field.key)[$index][column.key])
                "
                :disabled="disabled"
                :precision="column.precision || undefined"
                :controls="false"
                class="w-full"
                @update:model-value="(v) => setCell($index, column.key, v === undefined ? '' : v)"
              />

              <el-select
                v-else-if="column.type === 'select'"
                :model-value="String(rowsOf(field.key)[$index][column.key] ?? '')"
                :disabled="disabled"
                clearable
                :placeholder="'—'"
                @update:model-value="(v) => setCell($index, column.key, v ?? '')"
              >
                <el-option v-for="option in column.options" :key="option" :label="option" :value="option" />
              </el-select>

              <el-input
                v-else-if="column.type === 'textarea'"
                :model-value="String(rowsOf(field.key)[$index][column.key] ?? '')"
                type="textarea"
                :rows="1"
                :disabled="disabled"
                @update:model-value="(v) => setCell($index, column.key, v)"
              />

              <el-checkbox
                v-else-if="column.type === 'checkbox'"
                :model-value="Boolean(rowsOf(field.key)[$index][column.key])"
                :disabled="disabled"
                @update:model-value="(v) => setCell($index, column.key, v)"
              />

              <el-input
                v-else
                :model-value="String(rowsOf(field.key)[$index][column.key] ?? '')"
                :disabled="disabled"
                @update:model-value="(v) => setCell($index, column.key, v)"
              />
            </template>
          </el-table-column>

          <el-table-column v-if="!disabled" label="操作" width="70" align="center">
            <template #default="{ $index }">
              <el-button link type="danger" size="small" @click="removeRow($index)">删除</el-button>
            </template>
          </el-table-column>
        </el-table>

        <div class="table-help">
          <span v-if="field.help">{{ field.help }}</span>
          <el-button v-if="!disabled" size="small" type="primary" plain @click="addRow">
            <el-icon><Plus /></el-icon>&nbsp;加一行
          </el-button>
        </div>
      </div>
    </div>

    <p v-if="!inline && field.help && field.type !== 'table'" class="ff-help">{{ field.help }}</p>
  </div>
</template>

<style scoped>
.ff.is-full {
  grid-column: 1 / -1;
}

.ff-label {
  display: block;
  margin-bottom: 4px;
  font-size: 12.5px;
  font-weight: 600;
  color: var(--ot-text-muted);
}

.ff-required {
  color: var(--el-color-danger);
}

.ff-help {
  margin: 4px 0 0;
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

.w-full {
  width: 100%;
}

.group-box {
  border: 1px dashed var(--ot-border);
  border-radius: 8px;
  padding: 10px 12px 2px;
  background: var(--ot-surface-2);
}

/* ── 混合块：文字 + 内嵌控件 ───────────────────────────────── */
.mixed-box {
  border: 1px solid var(--ot-border);
  border-radius: 8px;
  padding: 10px 12px;
  background: var(--ot-surface);
  min-height: 72px;
}

.mixed-flow {
  white-space: pre-wrap;
  line-height: 2.1;
  font-size: 13px;
  color: var(--ot-text);
}

.mixed-text {
  white-space: pre-wrap;
}

.mixed-ctl {
  display: inline-block;
  vertical-align: middle;
  margin: 0 3px;
}

.mixed-ctl.is-block {
  display: block;
  margin: 8px 0;
}

.mixed-ctl.is-loose {
  margin-left: 0;
}

.loose-label {
  margin-right: 4px;
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

/* 内嵌控件的宽度按类型收窄，别在句子里撑成一大片 */
.mixed-ctl:not(.is-block) :deep(.el-input) {
  width: 150px;
}

.mixed-ctl:not(.is-block) :deep(.el-input-number) {
  width: 100px;
}

.mixed-ctl:not(.is-block) :deep(.el-select) {
  width: 150px;
}

.mixed-ctl:not(.is-block) :deep(.el-date-editor) {
  width: 140px;
}

.mixed-ctl:not(.is-block) :deep(.el-textarea) {
  width: 260px;
}

.is-inline {
  display: inline-block;
}

.group-fields {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 10px 20px;
}

.group-fields :deep(.ff.is-full) {
  grid-column: 1 / -1;
}

.group-empty {
  margin: 0 0 8px;
  font-size: 12px;
  color: var(--ot-text-faint);
}

.table-help {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-top: 6px;
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

.cell-unit {
  color: var(--ot-text-faint);
  font-weight: 400;
}

@media (max-width: 900px) {
  .group-fields {
    grid-template-columns: 1fr;
  }
}
</style>
