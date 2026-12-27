/**
 * ECharts 按需注册（只引入看板用到的图表与组件）。
 *
 * 这个模块只由 `echartsLoader.ts` 动态 import；入口包/公开站主包不得静态引用它。
 * 注册：Line/Bar/Pie/Heatmap/Funnel + Grid/Tooltip/Legend/Aria/VisualMap + Canvas 渲染器。
 */
import { BarChart, FunnelChart, HeatmapChart, LineChart, PieChart } from 'echarts/charts'
import {
  AriaComponent,
  GridComponent,
  LegendComponent,
  TooltipComponent,
  VisualMapComponent,
} from 'echarts/components'
import { init, use } from 'echarts/core'
import { CanvasRenderer } from 'echarts/renderers'

use([
  LineChart,
  BarChart,
  PieChart,
  HeatmapChart,
  FunnelChart,
  GridComponent,
  TooltipComponent,
  LegendComponent,
  AriaComponent,
  VisualMapComponent,
  CanvasRenderer,
])

export { init }
