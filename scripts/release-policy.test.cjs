'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const { versionFromDistance, circleBuildLocator, fetchCircleBuild, verifyCircleBuild } = require('./release-policy.cjs');
const sha = 'a'.repeat(40);
const owner = 'rogerioth';
const repo = 'Inventory_Kamera';
const validBuild = { status: 'success', branch: 'master', vcs_revision: sha,
  username: owner, reponame: repo, pull_requests: [] };
const workflowId = 'f8b8082c-3821-4e2b-9e3d-1f4451afae1c';
const jobId = 'e50a302f-d8f8-4947-84e2-70ece2d00d52';
const otherJobId = '86cacff8-8bcc-4c57-bba3-5bae551ac9cc';
const jobLink = `https://app.circleci.com/workflow/${workflowId}/job/${jobId}`;
const workflowJobs = `https://circleci.com/api/v2/workflow/${workflowId}/job`;
const buildUrl = number => `https://circleci.com/api/v1.1/project/github/${owner}/${repo}/${number}`;

test('release versions follow master history rather than run/rerun order', () => {
  assert.equal(versionFromDistance('1.3.17', 1), '1.3.18');
  assert.equal(versionFromDistance('1.3.17', 3), '1.3.20');
  assert.equal(versionFromDistance('1.3.17', 1), '1.3.18');
  for (const distance of [0, -1, 0.5, 65535]) {
    assert.throws(() => versionFromDistance('1.3.17', distance));
  }
});

test('only a CircleCI link to this repository or to one of its jobs can identify the build', () => {
  assert.deepEqual(circleBuildLocator('https://circleci.com/gh/rogerioth/Inventory_Kamera/9', owner, repo), { number: 9 });
  assert.deepEqual(circleBuildLocator(jobLink, owner, repo), { workflowId, jobId });
  for (const url of ['https://circleci.com.evil.example/gh/rogerioth/Inventory_Kamera/9',
    'https://circleci.com/gh/another/Inventory_Kamera/9',
    'https://circleci.com/gh/rogerioth/Inventory_Kamera/9?redirect=1',
    `https://app.circleci.com.evil.example/workflow/${workflowId}/job/${jobId}`,
    `https://circleci.com/workflow/${workflowId}/job/${jobId}`,
    `https://app.circleci.com/workflow/${workflowId}/job/${jobId}?redirect=1`,
    `https://app.circleci.com/workflow/${workflowId}/job/${jobId}/logs`,
    `https://app.circleci.com/workflow/${workflowId}/job/77`]) {
    assert.throws(() => circleBuildLocator(url, owner, repo), Error, url);
  }
});

test('a job link resolves to the build of the linked job through its workflow', async () => {
  const requests = [];
  const circle = async url => {
    requests.push(url);
    const body = url === workflowJobs
      ? { items: [{ id: otherJobId, job_number: 76, project_slug: `gh/${owner}/${repo}` },
        { id: jobId, job_number: 77, project_slug: `gh/${owner}/${repo}` }], next_page_token: null }
      : { ...validBuild, build_num: 77, workflows: { job_id: jobId } };
    return { ok: true, json: async () => body };
  };
  const build = await fetchCircleBuild(circleBuildLocator(jobLink, owner, repo), owner, repo, sha, circle);
  assert.equal(build.number, 77);
  assert.deepEqual(requests, [workflowJobs, buildUrl(77)]);
});

test('a build-number link needs the build alone', async () => {
  const requests = [];
  const circle = async url => {
    requests.push(url);
    return { ok: true, json: async () => validBuild };
  };
  const locator = circleBuildLocator('https://circleci.com/gh/rogerioth/Inventory_Kamera/72', owner, repo);
  assert.equal((await fetchCircleBuild(locator, owner, repo, sha, circle)).number, 72);
  assert.deepEqual(requests, [buildUrl(72)]);
});

test('a job link never resolves to another repository job, a missing job, or a different build', async () => {
  const linkedBuild = { ...validBuild, build_num: 77, workflows: { job_id: jobId } };
  const cases = [
    { name: 'job of another repository', requests: [workflowJobs],
      replies: [{ items: [{ id: jobId, job_number: 77, project_slug: 'gh/another/Inventory_Kamera' }] }] },
    { name: 'job outside its workflow', requests: [workflowJobs],
      replies: [{ items: [{ id: otherJobId, job_number: 76, project_slug: `gh/${owner}/${repo}` }], next_page_token: null }] },
    { name: 'workflow lookup refused', requests: [workflowJobs], status: 404, replies: [{}] },
    { name: 'build of another job', requests: [workflowJobs, buildUrl(77)],
      replies: [{ items: [{ id: jobId, job_number: 77, project_slug: `gh/${owner}/${repo}` }] },
        { ...linkedBuild, workflows: { job_id: otherJobId } }] },
    { name: 'build for another commit', requests: [workflowJobs, buildUrl(77)],
      replies: [{ items: [{ id: jobId, job_number: 77, project_slug: `gh/${owner}/${repo}` }] },
        { ...linkedBuild, vcs_revision: 'b'.repeat(40) }] }
  ];
  for (const { name, requests, replies, status } of cases) {
    const asked = [];
    const circle = async url => {
      asked.push(url);
      return { ok: status === undefined, status: status || 200, json: async () => replies[asked.length - 1] };
    };
    await assert.rejects(fetchCircleBuild(circleBuildLocator(jobLink, owner, repo), owner, repo, sha, circle), undefined, name);
    assert.deepEqual(asked, requests, name);
  }
});

test('passing PR builds, other SHAs, failures, and another repository never authorize release', () => {
  verifyCircleBuild(validBuild, sha, owner, repo);
  for (const override of [{ branch: 'feature/example' }, { vcs_revision: 'b'.repeat(40) },
    { status: 'failed' }, { username: 'someone' }, { reponame: 'other' },
    { pull_requests: [{ url: 'https://github.com/rogerioth/Inventory_Kamera/pull/20' }] }]) {
    assert.throws(() => verifyCircleBuild({ ...validBuild, ...override }, sha, owner, repo));
  }
});
