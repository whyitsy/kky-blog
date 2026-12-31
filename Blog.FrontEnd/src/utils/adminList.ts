/**
 * 管理后台列表的编辑态辅助。
 *
 * 编辑表单打开时，正在编辑的条目不在下方列表重复展示，
 * 避免同一份信息同时出现在表单与列表中；保存或取消后恢复。
 */
export function visibleAdminItems<T extends { id: string }>(
  items: readonly T[],
  editingId: string | null,
): T[] {
  if (!editingId) return [...items]
  return items.filter((item) => item.id !== editingId)
}
