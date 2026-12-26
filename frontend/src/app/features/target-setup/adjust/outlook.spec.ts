import { addUp, Outlook } from './outlook';

describe('addUp', () => {
  const person = (more: Partial<Outlook>): Outlook => ({
    target: 10,
    actual: 1,
    value: 4,
    speed: 2,
    ...more,
  });

  it('adds the people who have a forecast', () => {
    const nothingYet = person({ actual: 0, value: null, speed: null });
    expect(addUp([person({}), person({}), nothingYet])).toEqual({
      target: 30,
      actual: 2,
      value: 8,
      speed: 4,
    });
  });

  it('has no speed while nobody has a finished month', () => {
    expect(addUp([person({ speed: null }), person({ speed: null })]).speed).toBeNull();
    expect(addUp([]).value).toBeNull();
  });
});
