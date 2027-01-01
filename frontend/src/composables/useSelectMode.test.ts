import { describe, it, expect, vi } from 'vitest'
import { defineComponent, h, nextTick, ref } from 'vue'
import { mount } from '@vue/test-utils'
import { useSelectMode } from './useSelectMode'

function setup(initiallyAvailable = true) {
  const available = ref(initiallyAvailable)
  const blocked = ref(false)
  const clear = vi.fn()
  let mode!: ReturnType<typeof useSelectMode>
  const Host = defineComponent({
    setup() {
      mode = useSelectMode({ available, clear, blocked: () => blocked.value })
      return () => h('div', [h('input', { id: 'field' }), h('div', { id: 'plain' })])
    },
  })
  mount(Host, { attachTo: document.body })
  return { mode, available, blocked, clear }
}

function press(target: Element | Document = document, init: KeyboardEventInit = {}): KeyboardEvent {
  const ev = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true, ...init })
  target.dispatchEvent(ev)
  return ev
}

describe('useSelectMode', () => {
  it('starts off, turns on, and turning it off clears the selection', () => {
    const { mode, clear } = setup()
    expect(mode.selecting.value).toBe(false)
    mode.toggle()
    expect(mode.selecting.value).toBe(true)
    expect(clear).not.toHaveBeenCalled()
    mode.toggle()
    expect(mode.selecting.value).toBe(false)
    expect(clear).toHaveBeenCalledTimes(1)
  })

  it('calls afterEnd once the mode ended', () => {
    const afterEnd = vi.fn()
    const available = ref(true)
    const Host = defineComponent({
      setup() {
        const mode = useSelectMode({ available, clear: () => undefined, blocked: () => false, afterEnd })
        mode.toggle()
        mode.end()
        return () => h('div')
      },
    })
    mount(Host)
    expect(afterEnd).toHaveBeenCalledTimes(1)
  })

  it('end() leaves the mode and clears the selection', () => {
    const { mode, clear } = setup()
    mode.toggle()
    mode.end()
    expect(mode.selecting.value).toBe(false)
    expect(clear).toHaveBeenCalledTimes(1)
  })

  it('ends when it stops being available', async () => {
    const { mode, available, clear } = setup()
    mode.toggle()
    available.value = false
    await nextTick()
    expect(mode.selecting.value).toBe(false)
    expect(clear).toHaveBeenCalled()
    available.value = true
    await nextTick()
    expect(mode.selecting.value).toBe(false)
  })

  it('cannot be turned on while it is not available', () => {
    const { mode } = setup(false)
    mode.toggle()
    expect(mode.selecting.value).toBe(false)
  })

  describe('Escape', () => {
    it('leaves the mode', () => {
      const { mode, clear } = setup()
      mode.toggle()
      press(document.getElementById('plain')!)
      expect(mode.selecting.value).toBe(false)
      expect(clear).toHaveBeenCalled()
    })

    it('does nothing while the mode is off', () => {
      const { clear } = setup()
      press()
      expect(clear).not.toHaveBeenCalled()
    })

    it('leaves the mode on while the page says a dialog is open', () => {
      const { mode, blocked } = setup()
      mode.toggle()
      blocked.value = true
      press()
      expect(mode.selecting.value).toBe(true)
    })

    it.each(['dialog', 'alertdialog', 'menu', 'listbox'])('leaves the mode on while a %s is in the page', (role) => {
      const { mode } = setup()
      mode.toggle()
      const layer = document.createElement('div')
      layer.setAttribute('role', role)
      document.body.append(layer)
      press()
      layer.remove()
      expect(mode.selecting.value).toBe(true)
    })

    it('leaves the mode on when something already handled the key', () => {
      const { mode } = setup()
      mode.toggle()
      const handler = (e: Event) => e.preventDefault()
      document.addEventListener('keydown', handler, true)
      press()
      document.removeEventListener('keydown', handler, true)
      expect(mode.selecting.value).toBe(true)
    })

    it('leaves the mode on while typing in a field', () => {
      const { mode } = setup()
      mode.toggle()
      press(document.getElementById('field')!)
      expect(mode.selecting.value).toBe(true)
    })

    it('ignores other keys', () => {
      const { mode } = setup()
      mode.toggle()
      press(document, { key: 'Enter' })
      expect(mode.selecting.value).toBe(true)
    })

    it('stops listening once the host is gone', () => {
      const add = vi.spyOn(document, 'addEventListener')
      const remove = vi.spyOn(document, 'removeEventListener')
      const available = ref(true)
      const Host = defineComponent({
        setup() { useSelectMode({ available, clear: () => undefined, blocked: () => false }); return () => h('div') },
      })
      mount(Host).unmount()
      const added = add.mock.calls.filter(([type]) => type === 'keydown').length
      const removed = remove.mock.calls.filter(([type]) => type === 'keydown').length
      add.mockRestore(); remove.mockRestore()
      expect(added).toBe(1)
      expect(removed).toBe(1)
    })
  })
})
