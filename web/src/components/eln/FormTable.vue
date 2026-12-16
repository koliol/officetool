<script setup>
/**
 * 表格控件（可编辑 + 只读/打印两用）。
 *
 * 为什么不用 el-table：检验记录里的表格不只是"行列网格"——
 *   · 表头可能是两级的（「修约前 / 修约后」各自跨 3 列）；
 *   · 行可能是**固定标签**（进针数 1/2/3、平均值、RSD），不允许用户增删；
 *   · 底部还要挂自动计算行（平均值 / RSD），它不落库、只展示。
 * 这些都需要 rowspan/colspan 与"派生行"的直接控制，el-table 的列模型表达不了，
 * 硬套只会得到一堆特例。原生 table 反而更短、更可控，也天然适合打印。
 */
import { computed, ref } from 'vue'
import { ElMessage } from 'element-plus'

const props = defineProps({
  field: { type: Object, required: true },
  modelValue: { type: Array, default: () => [] },
  disabled: { type: Boolean, default: false },
  /** 打印/只读形态：不渲染输入控件，按纯文本输出 */
  print: { type: Boolean, default: false },
  /** 整条记录的数据：计算列要取记录级参数（如参比品浓度） */
  record: { type: Object, default: () => ({}) },
})

const emit = defineEmits(['update:modelValue'])

const columns = computed(() => props.field.columns ?? [])

/**
 * 计算列口径来源：后端 schema 字段名是 computed（列级）。
 * 兼容旧数据里可能出现的 computation 写法。
 */
function compOf(column) {
  return column?.computed ?? column?.computation ?? null
}

/** 每 parallelSize 行为一个样品平行组（默认 1 = 不分组） */
const parallelSize = computed(() => Math.max(1, Number(props.field.parallelSize) || 1))

/** 组内纵向合并的列（如样品名、平均值、RSD） */
const mergeColumns = computed(() => (Array.isArray(props.field.mergeColumns) ? props.field.mergeColumns : []))

/** 合并列的 td 行合并信息：组首行返回 rowspan，其余行跳过渲染 */
function spanInfo(rowIndex, column) {
  const size = parallelSize.value
  if (size <= 1 || !mergeColumns.value.includes(column.key)) {
    return { show: true, span: 1 }
  }

  const groupStart = Math.floor(rowIndex / size) * size
  if (rowIndex !== groupStart) return { show: false, span: 0 }

  return { show: true, span: Math.min(size, Math.max(1, rows.value.length - groupStart)) }
}


/** 固定行标签（空数组 = 自由行表格，允许增删行） */
const rowLabels = computed(() => {
  const labels = props.field.rowLabels ?? props.field.rows
  return Array.isArray(labels) ? labels : []
})

const fixed = computed(() => rowLabels.value.length > 0)

function blankRow() {
  const row = {}
  for (const column of columns.value) {
    row[column.key] = column.type === 'checkbox' ? false : ''
  }
  return row
}

/** 展示用行：固定行按标签数量对齐（缺的补空、多的截掉） */
const rows = computed(() => {
  const source = Array.isArray(props.modelValue) ? props.modelValue : []

  if (!fixed.value) {
    return source
  }

  return rowLabels.value.map((_, index) => ({ ...blankRow(), ...(source[index] ?? {}) }))
})

function commit(next) {
  emit('update:modelValue', next)
}

function setCell(rowIndex, columnKey, value) {
  const next = rows.value.map((row) => ({ ...row }))
  if (!next[rowIndex]) next[rowIndex] = blankRow()
  next[rowIndex][columnKey] = value

  // 合并列（样品名/平均值/RSD）只在组首行显示；改一次同步给同组其余平行行，
  // 保证数据里每行都有样品名，导出/复制时不会丢组标识。
  const size = parallelSize.value
  if (size > 1 && mergeColumns.value.includes(columnKey)) {
    const groupStart = Math.floor(rowIndex / size) * size
    const groupEnd = Math.min(next.length, groupStart + size)
    for (let i = groupStart; i < groupEnd; i++) {
      if (i === rowIndex) continue
      if (!next[i]) next[i] = blankRow()
      next[i][columnKey] = value
    }
  }

  commit(next)
}

function addRow() {
  commit([...rows.value.map((row) => ({ ...row })), blankRow()])
}

function removeRow(rowIndex) {
  const next = rows.value.map((row) => ({ ...row }))
  next.splice(rowIndex, 1)
  commit(next)
}

// ── 表头：有 group 时生成两级 ──────────────────────────────────────────

const headerRows = computed(() => {
  const cols = columns.value
  const grouped = cols.some((column) => String(column.group ?? '').trim())

  if (!grouped) {
    return {
      two: false,
      first: cols.map((column) => ({ label: column.label, colspan: 1, rowspan: 1, column })),
      second: [],
    }
  }

  const first = []
  const second = []
  let index = 0

  while (index < cols.length) {
    const group = String(cols[index].group ?? '').trim()

    if (!group) {
      // 无分组列占满两行，视觉上与两侧的父表头对齐
      first.push({ label: cols[index].label, colspan: 1, rowspan: 2, column: cols[index] })
      index++
      continue
    }

    let end = index
    while (end < cols.length && String(cols[end].group ?? '').trim() === group) end++

    first.push({ label: group, colspan: end - index, rowspan: 1, column: null })

    for (let i = index; i < end; i++) second.push(cols[i])

    index = end
  }

  return { two: true, first, second }
})

// ── 计算行（平均值 / RSD / 合计 / 最小 / 最大）────────────────────────

function numericColumnKeys() {
  return columns.value.filter((column) => column.type === 'number').map((column) => column.key)
}

function numbersOf(columnKey) {
  // 空格子不能当 0：Number('') === 0 会让平均值在没填数据时显示 0，
  // 看上去像系统替用户算了一个值，比留空危险得多。
  return rows.value
    .map((row) => row[columnKey])
    .filter((value) => value !== '' && value !== null && value !== undefined && value !== false)
    .map((value) => Number(value))
    .filter((value) => Number.isFinite(value))
}

function computeValue(op, columnKey) {
  const values = numbersOf(columnKey)

  if (values.length === 0) return ''

  const sum = values.reduce((a, b) => a + b, 0)
  const mean = sum / values.length

  switch (op) {
    case 'sum':
      return sum
    case 'min':
      return Math.min(...values)
    case 'max':
      return Math.max(...values)
    case 'avg':
      return mean
    case 'rsd': {
      if (values.length < 2 || mean === 0) return ''
      const variance = values.reduce((acc, value) => acc + (value - mean) ** 2, 0) / (values.length - 1)
      return (Math.sqrt(variance) / Math.abs(mean)) * 100
    }
    default:
      return ''
  }
}

/**
 * 横向求和：把若干固定行的同一列加起来（如 总Man糖 = Man4 + Man5 + Man6）。
 *
 * 参与求和的行由模板显式列出，不按命名推断 —— 糖型归组（例如"含半乳糖且
 * 唾液酸数不相等"）是受监管的计算口径，必须能在模板里被审核。
 */
function sumOfRows(rowKeys, columnKey) {
  if (!Array.isArray(rowKeys) || rowKeys.length === 0) return ''

  const labels = rowLabels.value
  let sum = 0
  let seen = 0

  rows.value.forEach((row, index) => {
    const label = String(labels[index] ?? '')
    if (!rowKeys.includes(label)) return

    const value = row[columnKey]
    if (value === '' || value === null || value === undefined) return

    const number = Number(value)
    if (!Number.isFinite(number)) return

    sum += number
    seen += 1
  })

  // 一行都没填就留空：显示 0 会被读成"合计为 0"，与"还没填"是两件事
  return seen === 0 ? '' : sum
}

const computedRows = computed(() => {
  const list = props.field.computedRows ?? props.field.computed
  return Array.isArray(list) ? list : []
})

function computedCellFor(computedRow, column) {
  // columns 为空 = 对全部数值列计算
  const scope = Array.isArray(computedRow.columns) && computedRow.columns.length
    ? computedRow.columns
    : numericColumnKeys()

  if (!scope.includes(column.key)) return ''

  const raw = computedRow.op === 'sumrows'
    ? sumOfRows(computedRow.rows, column.key)
    : computeValue(computedRow.op, column.key)

  if (raw === '' || !Number.isFinite(raw)) return ''

  const decimals = Number.isInteger(computedRow.decimals) ? computedRow.decimals : -1
  const rounded = roundValue(raw, computedRow.rounding, decimals)

  // 指定了小数位就固定输出（0.30 不能显示成 0.3：记录里位数本身有意义）
  if (decimals >= 0) return Number(rounded).toFixed(decimals)

  return formatNumber(rounded)
}

/**
 * 计算结果的修约。
 *
 * up / down 是「单向修约」：向一个方向取整，不做四舍五入 ——
 * RSD 只进不舍，是为了不因修约把超限结果"抹"回限内。
 * half-even = 四舍六入五成双（中国药典的修约规则）。
 * 用绝对值的整数/小数部分判断，避免浮点误差把 0.5 判成 0.4999999。
 */
function roundValue(value, mode, decimals) {
  if (!Number.isFinite(value)) return value
  if (!mode || mode === 'none') return value

  const places = Number.isInteger(decimals) && decimals >= 0 ? decimals : -1
  if (places < 0) return value

  const scale = 10 ** places
  const sign = value < 0 ? -1 : 1
  const scaled = Math.abs(value) * scale
  const epsilon = 1e-9

  if (mode === 'up') {
    return (sign * Math.ceil(scaled - epsilon)) / scale
  }

  if (mode === 'down') {
    return (sign * Math.floor(scaled + epsilon)) / scale
  }

  // half-even
  const floor = Math.floor(scaled)
  const diff = scaled - floor
  let rounded

  if (Math.abs(diff - 0.5) < epsilon) {
    rounded = floor % 2 === 0 ? floor : floor + 1
  } else {
    rounded = Math.round(scaled)
  }

  return (sign * rounded) / scale
}

function formatNumber(value) {
  if (value === '' || value === null || value === undefined) return ''
  if (typeof value !== 'number' || !Number.isFinite(value)) return String(value)

  const abs = Math.abs(value)

  if (abs >= 1000) return value.toFixed(0)
  if (abs >= 100) return value.toFixed(1)
  if (abs >= 1) return value.toFixed(2)

  return value.toFixed(3).replace(/0+$/, '').replace(/\.$/, '')
}

/**
 * 未声明精度的数值：原样输出，不做四舍五入。
 *
 * 记录是原始数据，纸面必须与录入一致。之前按数值大小"猜"小数位
 * （≥1 取两位），会把 17.525 打成 17.52，等于在打印环节篡改数据。
 * 只用 toPrecision 清理浮点运算噪声，不改变有效数字。
 */
function formatRawNumber(value) {
  if (!Number.isFinite(value)) return String(value)
  return String(Number(value.toPrecision(12)))
}

function display(row, column) {
  if (compOf(column)) {
    const comp = compOf(column)
    const raw = computedColumnValue(row, column)
    if (raw === '' || raw === null || raw === undefined || !Number.isFinite(Number(raw))) return ''
    const decimals = Number.isInteger(comp.decimals) && comp.decimals >= 0
      ? comp.decimals
      : -1
    if (decimals >= 0) return Number(raw).toFixed(decimals)
    return formatNumber(Number(raw))
  }

  const value = row?.[column.key]

  if (column.type === 'checkbox') return value ? '☑' : '☐'
  if (column.type === 'number') {
    const n = value === '' ? '' : Number(value)
    // 列上声明了 precision 就严格按该小数位显示（SOP 要求）；未声明则原样输出
    if (Number.isInteger(column.precision) && column.precision >= 0 && n !== '' && Number.isFinite(n)) {
      return n.toFixed(column.precision)
    }
    return n === '' ? '' : formatRawNumber(n)
  }
  return value === undefined || value === null ? '' : String(value)
}

/**
 * 计算列（外标法）：
 *   供试品表达量 = 供试品峰面积 ÷ 参比品峰面积 × 参比浓度 × 稀释倍数 × (参比消光系数 ÷ 供试品消光系数)
 *
 * 参比行由模板配置的正则匹配（如 ^Rf）。参比浓度是记录级字段（混合块里的输入框）。
 * 任一必需输入为空就返回空 —— 空表示"算不出来"，与 0 是两件事。
 */
function computedColumnValue(row, column, stack = []) {
  const c = compOf(column)
  if (!c || !row) return ''

  const guard = Array.isArray(stack) ? stack : []
  const myKey = column?.key
  if (myKey && guard.includes(myKey)) return ''
  const nextStack = myKey ? [...guard, myKey] : guard

  // 按行横向求和：一行一个样品时，合计 = 该行若干糖型列相加（缺值跳过，不当作 0）
  if (c.op === 'sumcolumns') {
    const keys = Array.isArray(c.sumColumns) ? c.sumColumns : []
    let sum = 0
    let seen = 0

    for (const key of keys) {
      const value = toNumber(row[key])
      if (value === null) continue
      sum += value
      seen += 1
    }

    if (seen === 0) return ''

    const decimals = Number.isInteger(c.decimals) ? c.decimals : -1
    return roundValue(sum, c.rounding, decimals)
  }

  // 受限四则运算：变量 = 本行其他列 / 记录级字段 / 常量；缺值或除零返回空（算不出来 ≠ 0）
  if (c.op === 'formula') {
    return evalFormula(row, c, nextStack)
  }

  // 按分组列（如样品名）统计：同组多行共享平均值 / RSD(%)
  if (c.op === 'groupavg' || c.op === 'grouprsd') {
    return groupStatValue(row, c, nextStack)
  }

  const matcher = new RegExp(c.refMatch, 'i')
  const ref = rows.value.find((r) => matcher.test(String(r?.[c.refColumn] ?? '')))
  if (!ref) return ''

  const area = toNumber(row[c.peakArea])
  const refArea = toNumber(ref[c.peakArea])
  const concentration = toNumber(props.record?.[c.refConcentration])

  if (area === null || refArea === null || concentration === null || refArea === 0) return ''

  let dilution = 1
  if (c.dilution) {
    const parsed = toNumber(row[c.dilution])
    if (parsed === null) return ''
    dilution = parsed
  }

  // 消光系数缺省按两者相同处理（比值 1）：多数项目确实相同，不能因为没填就不出结果
  let extinctionRatio = 1
  if (c.extinction) {
    const own = toNumber(row[c.extinction])
    const reference = toNumber(ref[c.extinction])
    if (own !== null && reference !== null && own !== 0) {
      extinctionRatio = reference / own
    }
  }

  return (area / refArea) * concentration * dilution * extinctionRatio
}

function applyComputedRounding(value, c) {
  const decimals = Number.isInteger(c?.decimals) ? c.decimals : -1
  const mode = c?.rounding || 'none'
  if (mode && mode !== 'none' && decimals >= 0) return roundValue(value, mode, decimals)
  return value
}

function columnValueForFormula(row, key, stack) {
  const col = columns.value.find((x) => x.key === key)
  if (!col) return null
  if (compOf(col)) {
    const v = computedColumnValue(row, col, stack)
    return v === '' || v === null || v === undefined ? null : toNumber(v)
  }
  return toNumber(row?.[key])
}

function formulaVariable(row, name, c, stack) {
  const def = c.vars?.[name]
  if (!def) throw new Error('变量未定义')
  if (def.column !== undefined) {
    const v = columnValueForFormula(row, def.column, stack)
    if (v === null) throw new Error('列缺值')
    return v
  }
  if (def.field !== undefined) {
    const v = toNumber(props.record?.[def.field])
    if (v === null) throw new Error('字段缺值')
    return v
  }
  const k = toNumber(def.const)
  if (k === null) throw new Error('常量非法')
  return k
}

/** 简易递归下降四则运算（不 eval，不函数调用）；任一变量缺值/除零 → 算不出（返回 ''） */
function evalFormula(row, c, stack) {
  try {
    const raw = String(c.expr || '')
    const compact = raw.replace(/\s+/g, '')
    const tokens = raw.match(/\d+(?:\.\d+)?|[A-Za-z_][A-Za-z0-9_]*|[()+\-*/]/g) || []
    if (!tokens.length || tokens.join('') !== compact) return ''

    let pos = 0
    const peek = () => tokens[pos]

    function factor() {
      const t = tokens[pos]
      if (t === undefined) throw new Error('意外结束')
      if (t === '+') { pos++; return factor() }
      if (t === '-') { pos++; return -factor() }
      if (t === '(') {
        pos++
        const v = expr()
        if (tokens[pos] !== ')') throw new Error('括号不匹配')
        pos++
        return v
      }
      pos++
      if (/^\d/.test(t)) return Number(t)
      return formulaVariable(row, t, c, stack)
    }

    function term() {
      let v = factor()
      while (peek() === '*' || peek() === '/') {
        const op = tokens[pos++]
        const r = factor()
        if (op === '*') v *= r
        else {
          if (r === 0) throw new Error('除零')
          v /= r
        }
      }
      return v
    }

    function expr() {
      let v = term()
      while (peek() === '+' || peek() === '-') {
        const op = tokens[pos++]
        const r = term()
        v = op === '+' ? v + r : v - r
      }
      return v
    }

    const value = expr()
    if (pos !== tokens.length || !Number.isFinite(value)) return ''
    return applyComputedRounding(value, c)
  } catch {
    return ''
  }
}

/** 按 groupBy 列分组，对被统计列（可为另一计算列）求平均或样本 RSD(%) */
function groupStatValue(row, c, stack) {
  const target = columns.value.find((x) => x.key === c.column)
  if (!target) return ''

  let members = []

  if (Number.isInteger(c.groupSize) && c.groupSize > 0) {
    // 固定平行组：每 groupSize 行为一组（如每样品 3 平行）
    const index = rows.value.indexOf(row)
    if (index < 0) return ''
    const start = Math.floor(index / c.groupSize) * c.groupSize
    members = rows.value.slice(start, start + c.groupSize)
  } else {
    const groupKey = String(row?.[c.groupBy] ?? '')
    if (!groupKey) return ''
    members = rows.value.filter((r) => String(r?.[c.groupBy] ?? '') === groupKey)
  }

  const values = []
  for (const r of members) {
    const v = compOf(target) ? computedColumnValue(r, target, stack) : toNumber(r?.[c.column])
    const n = toNumber(v)
    if (n !== null) values.push(n)
  }

  if (!values.length) return ''
  const mean = values.reduce((a, b) => a + b, 0) / values.length

  if (c.op === 'groupavg') return applyComputedRounding(mean, c)
  if (values.length < 2 || mean === 0) return ''

  const variance = values.reduce((acc, v) => acc + (v - mean) ** 2, 0) / (values.length - 1)
  return applyComputedRounding((Math.sqrt(variance) / Math.abs(mean)) * 100, c)
}

/** 空串/非数字都返回 null：Number('') === 0 会把"没填"当成 0 参与计算。 */
function toNumber(value) {
  if (value === '' || value === null || value === undefined) return null
  const number = Number(value)
  return Number.isFinite(number) ? number : null
}

// ── Excel 粘贴 ────────────────────────────────────────────────────────

const pasting = ref(false)

/** Excel 复制出来是 TSV；含制表/换行的单元格会被双引号包起来，需按状态机解析。 */
function parseTsv(text) {
  const result = []
  let row = []
  let cell = ''
  let quoted = false

  for (let i = 0; i < text.length; i++) {
    const ch = text[i]

    if (quoted) {
      if (ch === '"') {
        if (text[i + 1] === '"') {
          cell += '"'
          i++
        } else {
          quoted = false
        }
      } else {
        cell += ch
      }

      continue
    }

    if (ch === '"') {
      quoted = true
    } else if (ch === '\t') {
      row.push(cell)
      cell = ''
    } else if (ch === '\n') {
      row.push(cell)
      result.push(row)
      row = []
      cell = ''
    } else if (ch !== '\r') {
      cell += ch
    }
  }

  if (cell !== '' || row.length) {
    row.push(cell)
    result.push(row)
  }

  return result.filter((cells) => cells.length > 0)
}

function coerce(column, raw) {
  const text = String(raw ?? '').trim()

  if (column.type === 'checkbox') {
    return /^(是|true|1|√|✓|y|yes)$/i.test(text)
  }

  if (column.type === 'number') {
    if (text === '') return ''
    const number = Number(text.replace(/,/g, ''))
    return Number.isFinite(number) ? number : text
  }

  return String(raw ?? '')
}

function applyGrid(grid, startRow, startColumn) {
  if (!grid.length) return

  const target = rows.value.map((row) => ({ ...row }))
  const lastNeeded = startRow + grid.length

  if (!fixed.value && target.length < lastNeeded) {
    while (target.length < lastNeeded) target.push(blankRow())
  }

  let clipped = 0

  grid.forEach((cells, rowOffset) => {
    const rowIndex = startRow + rowOffset

    if (rowIndex >= target.length) {
      clipped++
      return
    }

    cells.forEach((raw, columnOffset) => {
      const column = columns.value[startColumn + columnOffset]
      if (!column) return

      target[rowIndex] = { ...target[rowIndex], [column.key]: coerce(column, raw) }
    })
  })

  commit(target)

  if (clipped > 0) {
    ElMessage.warning(`该表格行数固定为 ${target.length} 行，多出的 ${clipped} 行已忽略`)
  }
}

function onPaste(event, rowIndex, columnIndex) {
  if (props.disabled) return

  const text = event.clipboardData?.getData('text/plain') ?? ''

  if (!text) return

  // 单个值不拦：让浏览器按普通输入处理，避免破坏"粘贴一段文字到单元格"的直觉
  if (!/[\t\n]/.test(text)) return

  event.preventDefault()
  applyGrid(parseTsv(text), rowIndex, columnIndex)
}

async function pasteFromClipboard() {
  if (props.disabled) return

  pasting.value = true

  try {
    const text = await navigator.clipboard.readText()
    applyGrid(parseTsv(text), 0, 0)
    ElMessage.success('已从剪贴板填入')
  } catch {
    ElMessage.warning('浏览器不允许读取剪贴板：请点第一个单元格后直接 Ctrl+V')
  } finally {
    pasting.value = false
  }
}

defineExpose({ applyGrid, parseTsv })
</script>

<template>
  <div class="ft-wrap">
    <div v-if="!print" class="ft-toolbar">
      <span class="ft-hint">
        支持从 Excel 复制后，点第一个格子 <kbd>Ctrl</kbd>+<kbd>V</kbd> 直接粘贴
      </span>

      <span class="ft-actions">
        <el-button v-if="!disabled" size="small" plain :loading="pasting" @click="pasteFromClipboard">
          从 Excel 粘贴
        </el-button>
        <el-button v-if="!disabled && !fixed" size="small" type="primary" plain @click="addRow">
          + 加一行
        </el-button>
      </span>
    </div>

    <table class="ft" :class="{ 'is-print': print }">
      <thead>
        <tr>
          <th v-if="rowLabels.length" class="ft-rowlabel" :rowspan="headerRows.two ? 2 : 1">项目</th>
          <th
            v-for="(head, index) in headerRows.first"
            :key="`h1-${index}`"
            :colspan="head.colspan"
            :rowspan="head.rowspan"
            :class="{ 'is-group': head.colspan > 1 }"
          >
            {{ head.label }}
            <span v-if="head.column && head.column.unit" class="ft-unit">({{ head.column.unit }})</span>
          </th>
        </tr>
        <tr v-if="headerRows.two">
          <th v-for="column in headerRows.second" :key="`h2-${column.key}`">
            {{ column.label }}
            <span v-if="column.unit" class="ft-unit">({{ column.unit }})</span>
          </th>
        </tr>
      </thead>

      <tbody>
        <tr v-for="(row, rowIndex) in rows" :key="`r-${rowIndex}`">
          <th v-if="rowLabels.length" class="ft-rowlabel">
            {{ rowLabels[rowIndex] ?? '' }}
          </th>

          <template v-for="(column, columnIndex) in columns" :key="column.key">
          <td
            v-if="spanInfo(rowIndex, column).show"
            :rowspan="spanInfo(rowIndex, column).span > 1 ? spanInfo(rowIndex, column).span : undefined"
            :class="{ 'is-number': column.type === 'number' }"
            @paste="onPaste($event, rowIndex, columnIndex)"
          >
            <template v-if="print">
              <!-- 列级 printBlank：录入照常保存，纸面留空手写（水检测等过程数值） -->
              <span class="ft-value">{{ column.printBlank ? '' : display(row, column) }}</span>
            </template>

            <template v-else-if="compOf(column)">
              <!-- 计算列：由其他单元格算出，界面上只读（空 = 输入不全，算不出来） -->
              <span class="ft-value">{{ display(row, column) }}</span>
            </template>

            <template v-else>
              <el-input-number
                v-if="column.type === 'number'"
                :model-value="row[column.key] === '' || row[column.key] === undefined ? undefined : Number(row[column.key])"
                :disabled="disabled"
                :precision="Number.isInteger(column.precision) && column.precision >= 0 ? column.precision : undefined"
                :controls="false"
                class="ft-input"
                @update:model-value="(v) => setCell(rowIndex, column.key, v === undefined ? '' : v)"
              />

              <el-select
                v-else-if="column.type === 'select'"
                :model-value="String(row[column.key] ?? '')"
                :disabled="disabled"
                clearable
                placeholder="—"
                class="ft-input"
                @update:model-value="(v) => setCell(rowIndex, column.key, v ?? '')"
              >
                <el-option v-for="option in column.options" :key="option" :label="option" :value="option" />
              </el-select>

              <el-checkbox
                v-else-if="column.type === 'checkbox'"
                :model-value="Boolean(row[column.key])"
                :disabled="disabled"
                @update:model-value="(v) => setCell(rowIndex, column.key, v)"
              />

              <el-input
                v-else
                :model-value="String(row[column.key] ?? '')"
                type="textarea"
                :autosize="{ minRows: 1, maxRows: 4 }"
                resize="none"
                :disabled="disabled"
                class="ft-input is-multiline"
                @update:model-value="(v) => setCell(rowIndex, column.key, v)"
              />
            </template>
          </td>
          </template>

          <td v-if="!print && !disabled && !fixed" class="ft-op">
            <el-button link type="danger" size="small" @click="removeRow(rowIndex)">删除</el-button>
          </td>
        </tr>

        <tr v-for="(computedRow, index) in computedRows" :key="`c-${index}`" class="is-computed">
          <th v-if="rowLabels.length" class="ft-rowlabel">{{ computedRow.label }}</th>
          <td
            v-for="column in columns"
            :key="column.key"
            :class="{ 'is-number': column.type === 'number' }"
          >
            {{ computedCellFor(computedRow, column) }}
          </td>
          <td v-if="!print && !disabled && !fixed" class="ft-op"></td>
        </tr>

        <tr v-if="rows.length === 0">
          <td :colspan="columns.length + (rowLabels.length ? 1 : 0) + 1" class="ft-empty">
            暂无数据行
          </td>
        </tr>
      </tbody>
    </table>

    <p v-if="field.help && !print" class="ft-note">{{ field.help }}</p>
  </div>
</template>

<style scoped>
.ft-wrap {
  width: 100%;
}

.ft-toolbar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 6px;
}

.ft-hint {
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

.ft-hint kbd {
  padding: 1px 4px;
  border: 1px solid var(--ot-border);
  border-radius: 3px;
  font-size: 10.5px;
  background: var(--ot-surface-2);
}

.ft-actions {
  display: inline-flex;
  gap: 8px;
}

.ft {
  width: 100%;
  border-collapse: collapse;
  table-layout: fixed;
  font-size: 12.5px;
}

.ft th,
.ft td {
  border: 1px solid var(--ot-border);
  padding: 2px 4px;
  text-align: center;
  vertical-align: middle;
}

.ft thead th {
  background: var(--ot-surface-2);
  font-weight: 600;
  color: var(--ot-text);
  padding: 6px 4px;
}

.ft thead th.is-group {
  font-weight: 600;
}

.ft-rowlabel {
  width: 130px;
  background: var(--ot-surface-2);
  font-weight: 600;
  color: var(--ot-text-muted);
  font-size: 12px;
}

.ft td.is-number {
  text-align: right;
}

.ft :deep(.ft-input .el-input__wrapper),
.ft :deep(.ft-input .el-textarea__inner) {
  box-shadow: none;
  background: transparent;
  padding: 0 2px;
}

/* el-input-number 自带 150px 固定宽，而表格是 table-layout: fixed。
   不压回 100% 时数字会撑出单元格，被下一列的控件压住——看起来像"数值错位"。 */
.ft :deep(.el-input-number.ft-input) {
  width: 100%;
  min-width: 0;
}

.ft :deep(.ft-input .el-input__inner) {
  text-align: inherit;
}

.ft :deep(.is-multiline .el-textarea__inner) {
  font-size: 12.5px;
  line-height: 1.45;
}

.ft tr.is-computed td,
.ft tr.is-computed th {
  background: color-mix(in srgb, var(--ot-surface-2) 60%, transparent);
  color: var(--ot-text-muted);
  font-weight: 600;
}

.ft-op {
  width: 56px;
  border-left: none;
}

.ft-empty {
  color: var(--ot-text-faint);
  padding: 14px;
}

.ft-unit {
  font-size: 11px;
  color: var(--ot-text-faint);
  font-weight: 400;
}

.ft-note {
  margin: 6px 0 0;
  font-size: 11.5px;
  color: var(--ot-text-faint);
}

.ft.is-print {
  font-size: 12px;
}

.ft.is-print th,
.ft.is-print td {
  padding: 4px 6px;
}

.ft-value {
  white-space: pre-wrap;
  word-break: break-word;
}
</style>
