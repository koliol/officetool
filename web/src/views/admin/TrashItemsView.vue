<script setup>
/**
 * 回收站：记录 / 模板 / 规则的删除项。
 *
 * 删除后 30 天自动清除，期间可恢复。这里不做"临期提醒"——
 * 它是减负工具，不是待办系统，提醒只会变成噪音。
 */
import { onMounted, ref } from 'vue'
import { ElMessage, ElMessageBox } from 'element-plus'
import { entityTrashApi } from '../../api'

const props = defineProps({
  // 内嵌到「回收站」页时不要再渲染自己的页头，避免出现两个标题
  embedded: { type: Boolean, default: false },
})

const emit = defineEmits(['changed'])

const rows = ref([])
const loading = ref(false)
const kind = ref('')

const kindLabels = {
  template: '模板',
  rule: '规则',
  record: '记录',
}

async function reload() {
  loading.value = true

  try {
    rows.value = await entityTrashApi.list(kind.value || undefined)
  } catch (error) {
    ElMessage.error(error?.message || '加载回收站失败')
  } finally {
    loading.value = false
  }
}

async function restore(row) {
  try {
    await entityTrashApi.restore(row.id)
    ElMessage.success('已恢复')
    await reload()
    emit('changed')
  } catch (error) {
    // 编码被占用时会在这里返回 409，原因要原样展示，不能吞掉
    ElMessage.error(error?.message || '恢复失败')
  }
}

async function purge(row) {
  try {
    await ElMessageBox.confirm(
      `彻底删除后无法恢复：${row.code || row.name}。确定吗？`,
      '彻底删除',
      { type: 'warning' },
    )
  } catch {
    return
  }

  try {
    await entityTrashApi.purge(row.id)
    ElMessage.success('已彻底删除')
    await reload()
    emit('changed')
  } catch (error) {
    ElMessage.error(error?.message || '删除失败')
  }
}

onMounted(reload)
</script>

<template>
  <div class="page trash-items-page" :class="{ 'is-embedded': embedded }">
    <div v-if="!embedded" class="page-head">
      <div>
        <h1 class="page-head__title">回收站</h1>
        <p class="page-head__sub">删除的内容在此保留 30 天，到期自动清除；期间可随时恢复。</p>
      </div>

      <el-select v-model="kind" placeholder="全部类型" clearable style="width: 140px" @change="reload">
        <el-option label="模板" value="template" />
        <el-option label="规则" value="rule" />
        <el-option label="记录" value="record" />
      </el-select>
    </div>

    <div v-loading="loading" class="ot-panel">
      <el-table :data="rows" size="default" border>
        <el-table-column label="类型" width="90">
          <template #default="{ row }">{{ kindLabels[row.kind] ?? row.kind }}</template>
        </el-table-column>
        <el-table-column prop="code" label="编码 / 编号" min-width="200" />
        <el-table-column prop="name" label="名称" min-width="220" />
        <el-table-column prop="deletedBy" label="删除人" width="120" />
        <el-table-column prop="deletedAt" label="删除时间" width="170">
          <template #default="{ row }">{{ String(row.deletedAt).replace('T', ' ').slice(0, 19) }}</template>
        </el-table-column>
        <el-table-column label="剩余天数" width="100">
          <template #default="{ row }">{{ row.daysLeft }}</template>
        </el-table-column>
        <el-table-column label="操作" width="170">
          <template #default="{ row }">
            <el-button link type="primary" @click="restore(row)">恢复</el-button>
            <el-button link type="danger" @click="purge(row)">彻底删除</el-button>
          </template>
        </el-table-column>
      </el-table>

      <p v-if="!loading && rows.length === 0" class="empty">回收站是空的。</p>
    </div>
  </div>
</template>

<style scoped>
.trash-items-page {
  padding: 16px;
}

.trash-items-page.is-embedded {
  padding: 0;
}

.page-head {
  display: flex;
  align-items: flex-start;
  justify-content: space-between;
  gap: 12px;
  margin-bottom: 12px;
}

.empty {
  padding: 18px;
  text-align: center;
  color: #94a3b8;
}
</style>
