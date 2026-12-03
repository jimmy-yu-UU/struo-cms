import { describe, it, expect, vi } from 'vitest'
import { defineComponent, h, nextTick } from 'vue'
import { mount } from '@vue/test-utils'
import { SidebarProvider, useSidebar } from '@/components/ui/sidebar'
import { useSidebarShortcutGuard } from './useSidebarShortcutGuard'

const Probe = defineComponent({
  setup() {
    const sidebar = useSidebar()
    return () => h('span', { id: 'state' }, sidebar.state.value)
  },
})

function mountShell() {
  const Host = defineComponent({
    setup() {
      useSidebarShortcutGuard()
      return () => h(SidebarProvider, null, {
        default: () => [
          h(Probe),
          h('input', { id: 'in' }),
          h('textarea', { id: 'ta' }),
          h('select', { id: 'sel' }),
          h('div', { id: 'ce', contenteditable: 'true' }, h('p', { id: 'inner' }, 'x')),
          h('div', { id: 'plain' }),
        ],
      })
    },
  })
  return mount(Host, { attachTo: document.body })
}

function press(target: Element, init: KeyboardEventInit = { key: 'b', ctrlKey: true }): KeyboardEvent {
  const event = new KeyboardEvent('keydown', { bubbles: true, cancelable: true, ...init })
  target.dispatchEvent(event)
  return event
}

const state = () => document.getElementById('state')!.textContent

describe('useSidebarShortcutGuard', () => {
  it.each(['in', 'ta', 'sel', 'ce', 'inner'])('does not toggle the sidebar from #%s', async (id) => {
    const w = mountShell()
    const before = state()
    press(document.getElementById(id)!)
    await nextTick()
    expect(state()).toBe(before)
    press(document.getElementById(id)!, { key: 'b', metaKey: true })
    await nextTick()
    expect(state()).toBe(before)
    w.unmount()
  })

  it('still toggles the sidebar from the body and from a plain element', async () => {
    const w = mountShell()
    const before = state()
    press(document.getElementById('plain')!)
    await nextTick()
    expect(state()).not.toBe(before)
    press(document.body, { key: 'b', metaKey: true })
    await nextTick()
    expect(state()).toBe(before)
    w.unmount()
  })

  it('lets the editable element and its ancestors up to the document see the event, and leaves it uncancelled', () => {
    const w = mountShell()
    const onElement = vi.fn()
    const onDocument = vi.fn()
    const ce = document.getElementById('ce')!
    ce.addEventListener('keydown', onElement)
    document.addEventListener('keydown', onDocument)
    const event = press(ce)
    document.removeEventListener('keydown', onDocument)
    expect(onElement).toHaveBeenCalledTimes(1)
    expect(onDocument).toHaveBeenCalledTimes(1)
    expect(event.defaultPrevented).toBe(false)
    w.unmount()
  })

  it('does not hold back other keys, and stops guarding after unmount', async () => {
    const w = mountShell()
    const onWindow = vi.fn()
    window.addEventListener('keydown', onWindow)
    press(document.getElementById('in')!, { key: 'a', ctrlKey: true })
    expect(onWindow).toHaveBeenCalledTimes(1)
    onWindow.mockClear()
    press(document.getElementById('in')!)
    expect(onWindow).not.toHaveBeenCalled()
    w.unmount()
    press(document.body)
    expect(onWindow).toHaveBeenCalledTimes(1)
    window.removeEventListener('keydown', onWindow)
  })
})
