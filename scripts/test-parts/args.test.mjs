import assert from 'node:assert/strict';
import { test } from 'node:test';
import { UsageError, readArguments } from './args.mjs';

const refused = (args, message) =>
  assert.throws(
    () => readArguments(args),
    (error) => error instanceof UsageError && message.test(error.message),
  );

test('without arguments the computer decides how many parts, and the tests are built first', () => {
  assert.deepEqual(readArguments([]), {
    parts: undefined,
    only: undefined,
    configuration: 'Debug',
    build: true,
    record: false,
    report: undefined,
  });
});

test('a job of CI runs one part of all, of a build it already has', () => {
  const options = readArguments([
    '--part',
    '2/4',
    '-c',
    'Release',
    '--no-build',
    '--report',
    'out',
  ]);
  assert.equal(options.only, 2);
  assert.equal(options.parts, 4);
  assert.equal(options.configuration, 'Release');
  assert.equal(options.build, false);
  assert.equal(options.report, 'out');
});

test('a number of parts that is not a whole number above zero is refused', () => {
  for (const parts of ['0', '-1', '1.5', 'two', '']) refused([`--parts=${parts}`], /--parts/);
});

test('a part that is not one of all is refused', () => {
  for (const part of ['5/4', '0/4', '2', '2/', '']) refused([`--part=${part}`], /--part/);
});

test('what makes no sense together is refused', () => {
  refused(['--part', '1/2', '--parts', '2'], /--part/);
  refused(['--part', '1/2', '--record'], /--record/);
  refused(['--filter', 'x'], /--filter/);
});
