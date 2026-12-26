import { parseArgs } from 'node:util';

export const USAGE = `Usage:
  node scripts/test-parts/run.mjs [--parts <n>] [--part <k>/<n>] [--configuration <name>] [--no-build] [--record] [--report <folder>]`;

export class UsageError extends Error {}

/** Reads the command line, and throws a UsageError for one that makes no sense. Without `parts`, the computer decides. */
export function readArguments(args) {
  const values = parse(args);
  if (values.parts !== undefined && !/^[1-9]\d*$/.test(values.parts)) {
    throw new UsageError(`--parts needs a whole number above zero, not "${values.parts}".`);
  }
  const [, part, of] = /^([1-9]\d*)\/([1-9]\d*)$/.exec(values.part ?? '') ?? [];
  if (values.part !== undefined && !(Number(part) <= Number(of))) {
    throw new UsageError(`--part needs one part of all, as 2/4, not "${values.part}".`);
  }
  if (part && values.parts) throw new UsageError('--part already says how many parts there are.');
  if (part && values.record) throw new UsageError('--record needs the times of all parts.');
  if (values.report === '') throw new UsageError('--report needs a folder.');

  return {
    parts: part ? Number(of) : values.parts && Number(values.parts),
    only: part && Number(part),
    configuration: values.configuration,
    build: !values['no-build'],
    record: values.record,
    report: values.report,
  };
}

function parse(args) {
  try {
    return parseArgs({
      args,
      options: {
        parts: { type: 'string' },
        part: { type: 'string' },
        configuration: { type: 'string', short: 'c', default: 'Debug' },
        'no-build': { type: 'boolean', default: false },
        record: { type: 'boolean', default: false },
        report: { type: 'string' },
      },
    }).values;
  } catch (error) {
    throw new UsageError(error.message);
  }
}
