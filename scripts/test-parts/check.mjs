// The last job of CI: reads the reports of all parts, and fails unless they ran every test of the project once and passed.
import { readFileSync, readdirSync } from 'node:fs';
import { join } from 'node:path';
import { problemsOf } from './results.mjs';

const folder = process.argv[2];
const reports = readdirSync(folder, { recursive: true })
  .filter((file) => file.endsWith('.json'))
  .map((file) => JSON.parse(readFileSync(join(folder, file), 'utf8')))
  .sort((a, b) => a.part - b.part);

for (const { part, parts, passed, failed, skipped, minutes } of reports) {
  console.log(
    `Part ${part} of ${parts}: ${passed} passed, ${failed} failed, ${skipped.length} skipped, in ${minutes} minutes.`,
  );
}
const problems = problemsOf(reports, reports[0]?.parts ?? 1);
for (const problem of problems) console.error(problem);
if (!problems.length) console.log(`All ${reports[0].listed.count} tests ran, each in one part.`);
process.exitCode = problems.length ? 1 : 0;
