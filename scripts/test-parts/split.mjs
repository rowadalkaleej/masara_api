// Which classes run in which part. It depends only on the tests and on times.json, so every job of CI finds the same split
// by itself.

/** The class of a test method: `Integration.Tests.Home.HomeTests` or, nested, `Integration.Tests.Home.HomeTests+Late`. */
export const classOf = (method) => method.slice(0, method.lastIndexOf('.'));

/**
 * Spreads the classes of the test `methods` over `parts` parts that take about the same time: the longest first, each to
 * the part that has the least. `times` holds the seconds of the classes that were measured. A class without a time counts
 * as so many average methods, so a new class is always in one part.
 */
export function split(methods, times, parts) {
  const classes = new Map();
  for (const method of methods) {
    const name = classOf(method);
    classes.set(name, (classes.get(name) ?? 0) + 1);
  }

  const timed = [...classes].filter(([name]) => Object.hasOwn(times, name));
  const seconds = sum(timed.map(([name]) => times[name]));
  const average = seconds > 0 ? seconds / sum(timed.map(([, count]) => count)) : 1;
  const weighed = [...classes].map(([name, count]) => ({
    name,
    seconds: Object.hasOwn(times, name) ? times[name] : average * count,
  }));
  // Not by `localeCompare`, whose order depends on the computer.
  weighed.sort((a, b) => b.seconds - a.seconds || (a.name < b.name ? -1 : 1));

  const spread = Array.from({ length: parts }, () => ({ classes: [], seconds: 0 }));
  for (const { name, seconds } of weighed) {
    const least = spread.reduce((a, b) => (b.seconds < a.seconds ? b : a));
    least.classes.push(name);
    least.seconds += seconds;
  }
  return spread;
}

const sum = (numbers) => numbers.reduce((total, number) => total + number, 0);

/**
 * The settings of a run of these classes only. The dot at the end of each name keeps a class out whose name only starts the
 * same. As in tests/tests.runsettings, a run without tests fails.
 */
export function runSettings(classes) {
  // An empty filter would run every test.
  if (!classes.length) throw new Error('A part without classes has nothing to run.');
  const filter = classes.map((name) => `FullyQualifiedName~${escapeFilter(name)}.`).join('|');
  return `<?xml version="1.0" encoding="utf-8"?>
<RunSettings>
  <RunConfiguration>
    <TreatNoTestsAsError>true</TreatNoTestsAsError>
    <TestCaseFilter>${escapeXml(filter)}</TestCaseFilter>
  </RunConfiguration>
</RunSettings>
`;
}

const escapeFilter = (text) => text.replace(/[\\()&|=!~]/g, '\\$&');
const escapeXml = (text) => text.replaceAll('&', '&amp;').replaceAll('<', '&lt;');
