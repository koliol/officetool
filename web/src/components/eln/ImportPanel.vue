<script setup>
/**
 * 通用导入面板：一个按钮 + 一个下载模板。
 *
 * 为什么做成组件而不是每个页面各写一遍：五类实体的导入行为完全一样
 * （选文件 → 读 JSON → POST /api/import/{kind} → 展示逐条结果），
 * 复制五遍的话，改一处就要改五处，且迟早漏改。
 */
import { ref } from 'vue'
import { ElMessage } from 'element-plus'
import { api } from '../../api'

const props = defineProps({
  kind: { type: String, required: true },
  label: { type: String, default: '导入' },
  // 页头同时放两个面板时，两条「下载导入模板」会把按钮挤成一排，
  // 这时用外部统一的下载入口，这里只留按钮。
  showSample: { type: Boolean, default: true },
  // 由外部菜单触发时，不渲染自己的按钮（页头只留一个「导入」下拉）
  hideTrigger: { type: Boolean, default: false },
})

const emit = defineEmits(['done'])

const fileInput = ref(null)
const busy = ref(false)
const result = ref(null)
const showResult = ref(false)

function pick() {
  fileInput.value?.click()
}

async function onFile(event) {
  const file = event.target.files?.[0]
  event.target.value = ''
  if (!file) return

  busy.value = true

  try {
    const text = await file.text()
    const parsed = JSON.parse(text)
    const items = Array.isArray(parsed) ? parsed : parsed.items

    if (!Array.isArray(items)) {
      throw new Error('文件格式不对：应为 {"items": [ ... ]} 或一个数组。')
    }

    const { data } = await api.post(`/import/${props.kind}`, { items })
    result.value = data
    showResult.value = true
    emit('done')

    if (data.failed?.length) {
      ElMessage.warning(`导入完成：新增 ${data.created}，更新 ${data.updated}，失败 ${data.failed.length}`)
    } else {
      ElMessage.success(`导入完成：新增 ${data.created}，更新 ${data.updated}`)
    }
  } catch (error) {
    // 后端会把逐条失败放在响应里；这里只兜住"文件本身坏了"的情况
    ElMessage.error(error?.message || '导入失败')
  } finally {
    busy.value = false
  }
}

defineExpose({ open: pick, openSample: downloadSample })

async function downloadSample() {
  try {
    const { data } = await api.get(`/import/${props.kind}/sample`)
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' })
    const url = URL.createObjectURL(blob)
    const a = document.createElement('a')
    a.href = url
    a.download = `${props.kind}-import-sample.json`
    a.click()
    URL.revokeObjectURL(url)
  } catch (error) {
    ElMessage.error(error?.message || '下载模板失败')
  }
}
</script>

<template>
  <span class="import-panel">
    <el-button v-if="!hideTrigger" :loading="busy" @click="pick">{{ label }}</el-button>
    <el-button v-if="showSample && !hideTrigger" link type="primary" @click="downloadSample">下载导入模板</el-button>
    <input ref="fileInput" type="file" accept=".json" hidden @change="onFile" />

    <el-dialog v-model="showResult" title="导入结果" width="560px" append-to-body>
      <div v-if="result" class="result">
        <p class="summary">
          共 {{ result.total }} 条：新增 <b>{{ result.created }}</b>，
          更新 <b>{{ result.updated }}</b>，
          失败 <b class="bad">{{ result.failed?.length ?? 0 }}</b>
        </p>

        <el-table v-if="result.failed?.length" :data="result.failed" border size="small">
          <el-table-column prop="index" label="#" width="60" />
          <el-table-column prop="key" label="标识" min-width="160" />
          <el-table-column prop="message" label="失败原因" min-width="240" />
        </el-table>

        <p v-else class="ok">全部成功。</p>
      </div>
      <template #footer>
        <el-button type="primary" @click="showResult = false">知道了</el-button>
      </template>
    </el-dialog>
  </span>
</template>

<style scoped>
.import-panel {
  display: inline-flex;
  align-items: center;
  gap: 8px;
}

.summary {
  margin: 0 0 10px;
}

.bad {
  color: #c0392b;
}

.ok {
  margin: 0;
  color: #2e7d32;
}
</style>
