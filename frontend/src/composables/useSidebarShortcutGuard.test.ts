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

  it.each(['in', 'ta', 'sel'])('stops the event and cancels its default for the form field #%s', (id) => {
    const w = mountShell()
    const onWindow = vi.fn()
    window.addEventListener('keydown', onWindow)
    const event = press(document.getElementById(id)!)
    window.removeEventListener('keydown', onWindow)
    expect(onWindow).not.toHaveBeenCalled()
    expect(event.defaultPrevented).toBe(true)
    w.unmount()
  })

  it.each(['ce', 'inner'])('stops the event for #%s but leaves its default to the editor', (id) => {
    const w = mountShell()
    const onElement = vi.fn()
    const onDocument = vi.fn()
    const onWindow = vi.fn()
    const ce = document.getElementById('ce')!
    ce.addEventListener('keydown', onElement)
    document.addEventListener('keydown', onDocument)
    window.addEventListener('keydown', onWindow)
    const event = press(document.getElementById(id)!)
    document.removeEventListener('keydown', onDocument)
    window.removeEventListener('keydown', onWindow)
    expect(onElement).toHaveBeenCalledTimes(1)
    expect(onDocument).toHaveBeenCalledTimes(1)
    expect(onWindow).not.toHaveBeenCalled()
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
