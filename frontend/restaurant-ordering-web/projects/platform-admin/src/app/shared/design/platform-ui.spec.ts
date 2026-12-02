import { TestBed } from '@angular/core/testing';
import { PlatformDesignFixture } from './platform-ui.fixture';

describe('Platform design system', () => {
  const setup = () => {
    const fixture = TestBed.createComponent(PlatformDesignFixture);
    fixture.detectChanges();
    return fixture;
  };

  it('retains native controls, field labels and table semantics', () => {
    const { nativeElement: root } = setup();
    expect(root.querySelector('label[for=fixture-search]').textContent).toBe('Search');
    expect(root.querySelector('input#fixture-search.platform-field')).toBeNull();
    expect(root.querySelector('.platform-field > input#fixture-search').type).toBe('search');
    expect(root.querySelector('.platform-field > select#fixture-status')).not.toBeNull();
    expect(root.querySelector('button.platform-button--primary').type).toBe('button');
    expect(root.querySelector('table.platform-table caption').textContent).toBe('Status styles');
    expect(root.querySelectorAll('tbody th[scope=row]')).toHaveLength(3);
    expect(root.querySelector('.platform-badge--sar').textContent).toBe('SAR');
  });

  it('announces loading, empty, errors and notifications', () => {
    const { nativeElement: root } = setup();
    expect(root.querySelector('platform-state[kind=loading]').getAttribute('role')).toBe('status');
    expect(root.querySelector('.platform-spinner').getAttribute('aria-hidden')).toBe('true');
    expect(root.querySelector('platform-state[kind=empty]').getAttribute('role')).toBe('status');
    expect(root.querySelector('platform-state[kind=error]').getAttribute('role')).toBe('alert');
    expect(root.querySelector('platform-notice[tone=success]').getAttribute('role')).toBe('status');
  });

  it('uses the browser modal API and has an accessible dialog label', () => {
    const { nativeElement: root } = setup();
    const dialog: HTMLDialogElement = root.querySelector('dialog');
    dialog.showModal = vi.fn();
    root.querySelector('button.platform-button--primary').click();
    expect(dialog.showModal).toHaveBeenCalledOnce();
    expect(dialog.getAttribute('aria-label')).toBe('Confirmation');
    expect(dialog.querySelector('form')?.getAttribute('method')).toBe('dialog');
  });

  it('dismisses the dropdown with Escape and returns focus to the trigger', () => {
    const { nativeElement: root } = setup();
    const details: HTMLDetailsElement = root.querySelector('details');
    const summary = details.querySelector('summary')!;
    const action = details.querySelector('button')!;
    details.open = true;
    action.focus();
    action.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true }));
    expect(details.open).toBe(false);
    expect(document.activeElement).toBe(summary);
  });

  it('bounds pagination and accepts localized labels', () => {
    const fixture = setup();
    fixture.componentRef.setInput('language', 'ar');
    fixture.detectChanges();
    const nav: HTMLElement = fixture.nativeElement.querySelector('platform-pagination nav');
    const [previous, next] = Array.from(nav.querySelectorAll('button'));
    expect(nav.getAttribute('aria-label')).toBe('الصفحات');
    expect(previous.disabled).toBe(true);
    next.click();
    fixture.detectChanges();
    expect(nav.textContent).toContain('صفحة 2');
    expect(next.disabled).toBe(true);
    previous.click();
    fixture.detectChanges();
    expect(previous.disabled).toBe(true);
  });
});
