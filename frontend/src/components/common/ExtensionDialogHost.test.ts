import { describe, it, expect } from 'vitest'
import { defineComponent, h } from 'vue'
import { mount } from '@vue/test-utils'
import ExtensionDialogHost from './ExtensionDialogHost.vue'
import type { ActionContext } from '../../lib/extensions'

const context: ActionContext = {
  collection: 'posts', canRead: true, canWrite: true, canDelete: true, refresh: () => Promise.resolve(),
}
const Probe = defineComponent({
  props: { open: Boolean, context: { type: Object, required: true } },
  emits: ['update:open'],
  setup: (props, { emit }) => () => h('div', { class: 'probe', 'data-open': String(props.open), 'data-collection': (props.context as ActionContext).collection }, [
    h('button', { class: 'keep', onClick: () => emit('update:open', true) }),
    h('button', { class: 'shut', onClick: () => emit('update:open', false) }),
  ]),
})

describe('ExtensionDialogHost', () => {
  it('renders nothing for no dialog', () => {
    expect(mount(ExtensionDialogHost, { props: { dialog: null } }).find('.probe').exists()).toBe(false)
  })

  it('renders the component open, with its context', () => {
    const w = mount(ExtensionDialogHost, { props: { dialog: { component: Probe, context, key: 1 } } })
    expect(w.get('.probe').attributes('data-open')).toBe('true')
    expect(w.get('.probe').attributes('data-collection')).toBe('posts')
  })

  it('emits close only when the dialog reports it closed', async () => {
    const w = mount(ExtensionDialogHost, { props: { dialog: { component: Probe, context, key: 1 } } })
    await w.get('.keep').trigger('click')
    expect(w.emitted('close')).toBeUndefined()
    await w.get('.shut').trigger('click')
    expect(w.emitted('close')).toHaveLength(1)
  })

  it('remounts the dialog when the key changes', async () => {
    const w = mount(ExtensionDialogHost, { props: { dialog: { component: Probe, context, key: 1 } } })
    const before = w.get('.probe').element
    await w.setProps({ dialog: { component: Probe, context, key: 2 } })
    expect(w.get('.probe').element).not.toBe(before)
  })
})
