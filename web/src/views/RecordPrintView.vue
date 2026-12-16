<script setup>
/**
 * 检验记录打印页（#/print-record?id=1）。
 *
 * 为什么单独做一页而不是在填写页加 @media print：
 *   1. 填写页的控件是输入框，打印出来是"空框 + 灰边"，不是记录该有的样子；
 *   2. 顶部导航、侧栏、按钮都要在打印时消失，用 CSS 去藏容易漏；
 *   3. 打印版式有它自己的要求：A4 页边距、表格跨页不截断、签署栏贴在末尾。
 * 单独一页可以只关心"纸面长什么样"，也能直接复制链接给同事看。
 */
import { computed, nextTick, onMounted, ref } from 'vue'
import { current } from '../router'
import { elnApi } from '../api'
import { formatTime } from '../ui/format'
import FormTable from '../components/eln/FormTable.vue'

const record = ref(null)
const loading = ref(false)
const error = ref('')

const schema = computed(() => record.value?.schema ?? { sections: [] })
const data = computed(() => record.value?.data ?? {})

// 记录级文字覆盖与自定义段落（记录是模板副本，允许改字、加段落）
const contentOverrides = computed(() => data.value?.__content ?? {})
const extraTexts = computed(() => data.value?.__extra ?? {})

function displayField(field) {
  if (field?.type !== 'mixed') return field
  const override = contentOverrides.value[field.key]
  return override === undefined ? field : { ...field, content: override }
}

function sectionExtra(section) {
  const list = extraTexts.value?.[section.key]
  return Array.isArray(list) ? list.filter((p) => String(p?.text ?? '').trim().length > 0) : []
}

const statusText = computed(() => {
  switch (record.value?.status) {
    case 'Draft':
      return '草稿（未提交）'
    case 'Submitted':
      return '已提交'
    case 'Voided':
      return '已作废'
    default:
      return record.value?.status ?? '-'
  }
})

function valueOf(key) {
  const value = data.value?.[key]
  return value === undefined || value === null ? '' : value
}

function isEmpty(value) {
  if (Array.isArray(value)) return value.length === 0
  return value === '' || value === undefined || value === null
}

/**
 * 横线宽度档：文字类（批号/编号/SN）与 rpm 需要写得下，
 * 其余数值（μl/℃/min）保持窄档。按字段类型与单位推断，
 * 不逐字段配置——否则每加一个模板就要再调一次宽度。
 */
function isWideField(field) {
  if (field?.type !== 'number') return true
  return String(field?.unit ?? '').toLowerCase() === 'rpm'
}

function displayScalar(field, value) {
  if (isEmpty(value)) return ''

  if (field.type === 'checkbox') return value ? '☑ 是' : '☐ 否'

  if (field.type === 'select' && field.multiple) {
    if (!Array.isArray(value)) return String(value)
    // 检测器要写成 2489-2998 这种仪器惯用写法；其它多选仍用顿号
    return value.join(field.optionsFrom === 'instruments.detectors' ? '-' : '、')
  }

  if (field.type === 'number') {
    const number = Number(value)
    if (!Number.isFinite(number)) return String(value)
    // 与录入时一致的小数位：列/字段上没写就原样输出，不做四舍五入
    return String(value)
  }

  return String(value)
}

/** 混合块：把 {{key}} 换成"下划线值"，文字与值在同一句里流动 */
function mixedSegments(field) {
  const content = String(field.content ?? '')
  const parts = []
  const pattern = /\{\{\s*([A-Za-z][A-Za-z0-9_]*)\s*\}\}/g

  let lastIndex = 0
  let match

  while ((match = pattern.exec(content)) !== null) {
    if (match.index > lastIndex) {
      parts.push({ text: content.slice(lastIndex, match.index) })
    }

    const child = (field.fields ?? []).find((item) => item.key === match[1])
    parts.push({
      value: displayScalar(child ?? { type: 'text' }, valueOf(match[1])),
      placeholder: child?.label ?? match[1],
      // 带上字段定义：句内值同样要能留白手写、按类型分宽度档
      field: child,
    })

    lastIndex = pattern.lastIndex
  }

  if (lastIndex < content.length) {
    parts.push({ text: content.slice(lastIndex) })
  }

  return parts
}

async function load() {
  const id = Number(current.query.id)

  if (!id) {
    error.value = '缺少记录 id'
    return
  }

  loading.value = true

  try {
    record.value = await elnApi.records.get(id)
    await nextTick()

    // 从记录页点「打印」时带 auto=1，进来直接弹打印对话框
    if (current.query.auto === '1') {
      window.print()
    }
  } catch (e) {
    error.value = e.friendlyMessage || '记录加载失败（可能已无权限或记录已删除）'
  } finally {
    loading.value = false
  }
}

function doPrint() {
  window.print()
}

function doClose() {
  window.close()
}

onMounted(load)
</script>

<template>
  <div class="print-shell">
    <div class="print-toolbar">
      <el-button type="primary" @click="doPrint">打印</el-button>
      <el-button @click="doClose">关闭</el-button>
      <span class="print-tip">打印对话框里选「另存为 PDF」即可归档</span>
    </div>

    <el-empty v-if="error" :description="error" />

    <div v-else-if="record" class="print-page">
      <section v-for="section in schema.sections" :key="section.key" class="doc-section">
        <h2 class="section-title">{{ section.title }}</h2>

        <div class="section-body">
          <template v-for="field in (section.fields ?? []).map(displayField)" :key="field.key">
            <!-- 表格：整块占满，保留两级表头与固定行；结果表上下留一行裁剪距离 -->
            <div v-if="field.type === 'table'" class="print-field is-block is-table">
              <p class="field-label">{{ field.label }}</p>
              <FormTable :field="field" :model-value="valueOf(field.key)" :record="data" print />
            </div>

            <!-- 混合块：文字 + 句内值 -->
            <div v-else-if="field.type === 'mixed'" class="print-field is-block">
              <p class="mixed-text">
                <template v-for="(part, index) in mixedSegments(field)" :key="index">
                  <!-- printContent=false：SOP 正文只在录入时显示，不落到纸面 -->
                  <span v-if="part.text !== undefined && field.printContent !== false">{{ part.text }}</span>
                  <span v-else-if="part.text !== undefined" />
                  <span
                    v-else
                    class="mixed-value"
                    :class="{
                      'is-empty': !part.value || part.field?.printBlank,
                      'is-wide': isWideField(part.field),
                      'is-narrow': !isWideField(part.field),
                    }"
                  >
                    {{ part.field?.printBlank ? '　' : (part.value || '　') }}
                  </span>
                </template>
              </p>

              <!-- 没被文字引用的内嵌控件单独列在块尾，避免数据显示不出来 -->
              <p v-if="(field.fields ?? []).some((child) => !String(field.content ?? '').includes(`{{${child.key}}}`))" class="mixed-extra">
                <template v-for="child in field.fields" :key="child.key">
                  <template v-if="!String(field.content ?? '').includes(`{{${child.key}}}`)">
                    <span class="extra-label">{{ child.label }}：</span>
                    <span class="mixed-value">{{ displayScalar(child, valueOf(child.key)) || '　' }}</span>
                  </template>
                </template>
              </p>
            </div>

            <!-- 多行文本：整块。printHidden=true 的（SOP 正文）不出现在纸面 -->
            <div v-else-if="field.type === 'textarea' && field.printHidden === true" />
            <div v-else-if="field.type === 'textarea'" class="print-field is-block">
              <p class="field-label">{{ field.label }}</p>
              <p class="field-multiline">{{ displayScalar(field, valueOf(field.key)) || '　' }}</p>
            </div>

            <!-- 其余：标签 + 下划线值 -->
            <div v-else class="print-field">
              <span class="field-label">{{ field.label }}</span>
              <span
                class="field-value"
                :class="{
                  'is-empty': isEmpty(valueOf(field.key)) || field.printBlank,
                  'is-wide': isWideField(field),
                  'is-narrow': !isWideField(field),
                }"
              >
                {{ field.printBlank ? '　' : (displayScalar(field, valueOf(field.key)) || '　') }}
              </span>
            </div>
          </template>

          <!-- 记录里追加的说明段落 -->
          <div v-for="(para, i) in sectionExtra(section)" :key="'x' + i" class="print-field is-block print-extra">
            <p class="mixed-text">{{ para.text }}</p>
          </div>
        </div>
      </section>

    </div>
  </div>
</template>

<style scoped>
.print-shell {
  min-height: 100vh;
  background: #eef1f5;
  padding: 18px 0 40px;
}

.print-toolbar {
  width: 210mm;
  margin: 0 auto 12px;
  display: flex;
  align-items: center;
  gap: 10px;
}

.print-tip {
  font-size: 12px;
  color: #64748b;
}

.print-page {
  width: 210mm;
  min-height: 297mm;
  margin: 0 auto;
  padding: 16mm 16mm 14mm;
  background: #fff;
  box-shadow: 0 4px 18px rgba(15, 23, 42, 0.12);
  color: #0f172a;
  font-size: 12.5px;
  line-height: 1.6;
}

.doc-head {
  text-align: center;
  border-bottom: 2px solid #0f172a;
  padding-bottom: 8px;
  margin-bottom: 10px;
}

.doc-title {
  margin: 0;
  font-size: 20px;
  letter-spacing: 4px;
  font-weight: 700;
}

.doc-sub {
  margin: 4px 0 0;
  font-size: 12px;
  color: #475569;
}

.meta {
  width: 100%;
  border-collapse: collapse;
  margin-bottom: 12px;
  font-size: 12px;
}

.meta th,
.meta td {
  border: 1px solid #94a3b8;
  padding: 4px 8px;
  text-align: left;
}

.meta th {
  width: 70px;
  background: #f1f5f9;
  font-weight: 600;
  color: #334155;
  white-space: nowrap;
}

.mono {
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  font-size: 11.5px;
}

.doc-section {
  margin-top: 14px;
}

.section-title {
  margin: 0 0 6px;
  font-size: 13.5px;
  font-weight: 700;
  padding-left: 6px;
  border-left: 3px solid #0f172a;
}

.section-body {
  display: flex;
  flex-wrap: wrap;
  gap: 4px 18px;
}

.print-field {
  flex: 1 1 46%;
  display: flex;
  align-items: baseline;
  gap: 6px;
  min-width: 0;
}

.print-field.is-block {
  flex-basis: 100%;
  display: block;
}

/* 结果表上下留一行裁剪距离：沿空白处剪下即可单独归档/粘贴 */
.print-field.is-table {
  margin: 22px 0;
}

/* 记录追加的段落：贴正文排版，不加额外框线 */
.print-extra {
  margin: 6px 0;
}

.field-label {
  margin: 0;
  color: #334155;
  white-space: nowrap;
}

/* 横线长度按字段类型分档：文字类（批号/编号/SN）要写得下，
   数值类（μl/℃/min）够用即可；rpm 这类数值实际要写 4~5 位，按文字档处理。 */
.mixed-value.is-wide {
  min-width: 150px;
}

.mixed-value.is-narrow {
  min-width: 56px;
}

.field-value.is-wide {
  min-width: 150px;
}

.field-value.is-narrow {
  min-width: 56px;
}

.field-value,
.mixed-value {
  flex: 1;
  min-width: 60px;
  border-bottom: 1px solid #64748b;
  padding: 0 4px 1px;
  word-break: break-word;
}

.mixed-value.is-empty,
.field-value.is-empty {
  color: transparent;
}

.field-multiline {
  margin: 2px 0 0;
  padding: 6px 8px;
  border: 1px solid #cbd5e1;
  min-height: 44px;
  white-space: pre-wrap;
  word-break: break-word;
}

.mixed-text {
  margin: 0;
  line-height: 2.1;
  /* 作者写模板时的换行就是版式的一部分（每句一行），不能被折叠掉 */
  white-space: pre-line;
}

.mixed-extra {
  margin: 4px 0 0;
  font-size: 12px;
  color: #334155;
}

.extra-label {
  color: #475569;
}

.sign-block {
  margin-top: 22px;
  border-top: 1px dashed #94a3b8;
  padding-top: 10px;
}

.sign-line {
  display: flex;
  gap: 40px;
  margin: 0;
  font-size: 12.5px;
}

.sign-item {
  color: #334155;
}

.sign-slot {
  display: inline-block;
  min-width: 110px;
  border-bottom: 1px solid #334155;
  padding: 0 6px;
}

.sign-hint {
  margin: 10px 0 0;
  font-size: 10.5px;
  color: #94a3b8;
  text-align: right;
}

@media print {
  .print-shell {
    background: #fff;
    padding: 0;
  }

  .print-toolbar {
    display: none;
  }

  .print-page {
    width: auto;
    min-height: 0;
    margin: 0;
    padding: 0;
    box-shadow: none;
    font-size: 11.5px;
  }

  @page {
    size: A4;
    margin: 14mm 14mm 12mm;
  }

  .doc-section,
  .sign-block {
    break-inside: avoid;
  }

  .meta tr,
  .doc-section table tr {
    break-inside: avoid;
  }
}
</style>
