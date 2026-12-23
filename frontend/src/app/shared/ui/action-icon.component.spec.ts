import { TestBed } from '@angular/core/testing';
import { ActionIconComponent, ActionIconName } from './action-icon.component';

describe('ActionIconComponent', () => {
  function render(name: ActionIconName): SVGElement {
    const fixture = TestBed.createComponent(ActionIconComponent);
    fixture.componentRef.setInput('name', name);
    fixture.detectChanges();
    return (fixture.nativeElement as HTMLElement).querySelector('svg')!;
  }

  it('draws the shape in its own colour, hidden from assistive technology', () => {
    const icon = render('view');
    expect(icon.getAttribute('aria-hidden')).toBe('true');
    expect(icon.style.getPropertyValue('--tone')).toBe('#2563eb');
    expect(icon.querySelectorAll('path.soft, path.solid').length).toBe(2);
    expect(render('delete').style.getPropertyValue('--tone')).toBe('#dc2626');
  });

  it('draws the plus of "add" over a filled circle', () => {
    expect([...render('add').querySelectorAll('path')].map((p) => p.className.baseVal)).toEqual([
      'solid',
      'cut',
    ]);
  });
});
