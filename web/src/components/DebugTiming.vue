<script setup>
/**
 * 导航耗时探针（仅 #/...?debug=1 时显示）。
 *
 * 为什么需要：用户反馈"点实验记录要 3 秒才跳"，但从机制上看路由是同步的，
 * 必须区分是「主线程长任务」「请求慢」还是「渲染慢」。这里把一次 hashchange 之后
 * 的首帧时间、期间发起的 XHR 耗时、以及长任务时长直接写在页面上，
 * 不用开 DevTools 也能读到数字。
 */
import { onMounted, onUnmounted, ref } from 'vue'

const info = ref('')
const visible = ref(false)
let observer = null
let timer = null

function enabled() {
  if (typeof window === 'undefined') return false
  if (window.location.hash.includes('debug=1')) {
    sessionStorage.setItem('dzjlb.debugTiming', '1')
  }
  return sessionStorage.getItem('dzjlb.debugTiming') === '1'
}

function onHashChange() {
  if (!enabled()) return
  const t0 = performance.now()
  let lt = []

  // 双 rAF 近似"下一帧已绘制"
  requestAnimationFrame(() => {
    requestAnimationFrame(() => {
      const paint = Math.round(performance.now() - t0)

      if (timer) clearTimeout(timer)
      timer = setTimeout(() => {
        const resources = performance
          .getEntriesByType('resource')
          .filter((r) => r.initiatorType === 'xmlhttprequest' && r.startTime >= t0 - 30)
          .map((r) => `${(r.name.split('/api')[1] || r.name).slice(0, 40)}=${Math.round(r.duration)}ms`)

        info.value = `切换=${paint}ms｜请求 ${resources.length ? resources.join(' ') : '无'}｜长任务 ${lt.length ? lt.map(Math.round).join('/') + 'ms' : '无'}`
        lt = []
      }, 900)
    })
  })

  // 记录切换后 1.2s 内的长任务
  if (observer) {
    lt = []
    observer.disconnect()
    observer = new PerformanceObserver((list) => {
      lt.push(...list.getEntries().map((e) => e.duration))
    })
    try {
      observer.observe({ entryTypes: ['longtask'] })
    } catch {
      // 浏览器不支持 longtask：只报首帧与请求
    }
  }
}

onMounted(() => {
  if (!enabled()) return
  visible.value = true
  if (typeof PerformanceObserver !== 'undefined') {
    try {
      observer = new PerformanceObserver(() => {})
      observer.observe({ entryTypes: ['longtask'] })
    } catch {
      observer = null
    }
  }
  window.addEventListener('hashchange', onHashChange)
})

onUnmounted(() => {
  window.removeEventListener('hashchange', onHashChange)
  if (timer) clearTimeout(timer)
  observer?.disconnect()
})
</script>

<template>
  <div v-if="visible" class="debug-badge">
    <span class="debug-badge__tag">debug</span>
    {{ info || '点一次导航后这里会显示耗时' }}
  </div>
</template>

<style scoped>
.debug-badge {
  position: fixed;
  right: 12px;
  bottom: 12px;
  z-index: 9999;
  max-width: 70vw;
  padding: 6px 10px;
  border-radius: 6px;
  background: rgba(15, 23, 42, 0.88);
  color: #e2e8f0;
  font-size: 12px;
  line-height: 1.5;
  font-family: ui-monospace, SFMono-Regular, Menlo, monospace;
  pointer-events: none;
}
.debug-badge__tag {
  display: inline-block;
  margin-right: 6px;
  padding: 0 4px;
  border-radius: 3px;
  background: #f59e0b;
  color: #1f2937;
  font-weight: 700;
}
</style>
