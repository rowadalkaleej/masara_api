import assert from 'node:assert/strict';
import { test } from 'node:test';
import { classOf, runSettings, split } from './split.mjs';

const classesOf = (parts) => parts.map(({ classes }) => classes);

test('the class of a method, also when it is nested in another', () => {
  assert.equal(classOf('T.Home.HomeTests.Opens'), 'T.Home.HomeTests');
  assert.equal(classOf('T.Home.HomeTests+Late.Opens'), 'T.Home.HomeTests+Late');
});

test('the classes are spread by time and not by their number', () => {
  const parts = split(
    ['T.Long.A', 'T.B.A', 'T.C.A', 'T.D.A'],
    { 'T.Long': 30, 'T.B': 10, 'T.C': 10, 'T.D': 9 },
    2,
  );
  assert.deepEqual(classesOf(parts), [['T.Long'], ['T.B', 'T.C', 'T.D']]);
  assert.deepEqual(
    parts.map(({ seconds }) => seconds),
    [30, 29],
  );
});

test('every class is in one part, also a new one, which counts as average for each of its methods', () => {
  const parts = split(['T.Old.A', 'T.Old.B', 'T.New.A', 'T.New.B', 'T.New.C'], { 'T.Old': 4 }, 2);
  assert.deepEqual(classesOf(parts), [['T.New'], ['T.Old']]);
  assert.equal(parts[0].seconds, 6);
});

test('the split does not depend on the order of the list, or on a class that is gone', () => {
  const methods = ['T.C.A', 'T.A.A', 'T.B.A', 'T.D.A'];
  assert.deepEqual(split(methods, {}, 3), split(methods.toReversed(), { 'T.Gone': 100 }, 3));
});

test('the filter of a class does not match one whose name starts the same, or one nested in it', () => {
  const settings = runSettings(['T.Home', 'T.Home+Late']);
  assert.match(
    settings,
    /<TestCaseFilter>FullyQualifiedName~T\.Home\.\|FullyQualifiedName~T\.Home\+Late\.<\/TestCaseFilter>/,
  );
  assert.match(settings, /<TreatNoTestsAsError>true<\/TreatNoTestsAsError>/);
});

test('a part without classes is refused, because an empty filter runs every test', () => {
  assert.throws(() => runSettings([]));
});
