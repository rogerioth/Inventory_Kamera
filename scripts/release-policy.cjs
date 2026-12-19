'use strict';

function versionFromDistance(baseline, distance) {
  if (!/^\d+\.\d+\.\d+$/.test(baseline) || !Number.isSafeInteger(distance) || distance < 1) {
    throw new Error('A release requires a three-part baseline and at least one new master commit.');
  }
  const parts = baseline.split('.').map(Number);
  parts[2] += distance;
  if (parts.some(part => part > 65534)) throw new Error('Version exceeds the Windows assembly version limit.');
  return parts.join('.');
}

// CircleCI links its commit status to the job it ran. The link names the workflow and
// job by UUID (https://app.circleci.com/workflow/<id>/job/<id>); statuses before
// December 2026 carried the build number (https://circleci.com/gh/<owner>/<repo>/<n>).
const uuid = '[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}';
const jobLink = new RegExp(`^/workflow/(${uuid})/job/(${uuid})$`);

function circleBuildLocator(targetUrl, owner, repo) {
  const url = new URL(targetUrl);
  const prefix = `/gh/${owner}/${repo}/`;
  if (url.origin === 'https://circleci.com' && url.pathname.startsWith(prefix) &&
      /^\d+$/.test(url.pathname.slice(prefix.length)) && !url.search && !url.hash) {
    return { number: Number(url.pathname.slice(prefix.length)) };
  }
  const link = jobLink.exec(url.pathname);
  if (url.origin === 'https://app.circleci.com' && link && !url.search && !url.hash) {
    return { workflowId: link[1], jobId: link[2] };
  }
  throw new Error('The required status does not link to this repository on CircleCI.');
}

// A job UUID is not a lookup key. The public v2 API lists the jobs of its workflow.
async function circleJobNumber(locator, owner, repo, get) {
  let page = '';
  for (let pages = 0; pages < 5; pages++) {
    const data = await get(`https://circleci.com/api/v2/workflow/${locator.workflowId}/job${page}`);
    const job = (data.items || []).find(item => item.id === locator.jobId);
    if (job) {
      if (job.project_slug !== `gh/${owner}/${repo}` || !Number.isSafeInteger(job.job_number)) {
        throw new Error('The linked CircleCI job does not belong to this repository.');
      }
      return job.job_number;
    }
    if (!data.next_page_token) break;
    page = `?page-token=${encodeURIComponent(data.next_page_token)}`;
  }
  throw new Error('The linked CircleCI job is not part of its workflow.');
}

// The CircleCI build behind a successful status. It must be the successful master
// build of exactly this commit, and for a job link the linked job itself.
async function fetchCircleBuild(locator, owner, repo, sha, fetchImpl = fetch) {
  const get = async url => {
    const response = await fetchImpl(url);
    if (!response.ok) throw new Error(`CircleCI verification returned HTTP ${response.status}.`);
    return response.json();
  };
  let jobId;
  let number = locator.number;
  if (!number) {
    jobId = locator.jobId;
    number = await circleJobNumber(locator, owner, repo, get);
  }
  const build = await get(`https://circleci.com/api/v1.1/project/github/${owner}/${repo}/${number}`);
  verifyCircleBuild(build, sha, owner, repo);
  if (jobId && build.workflows?.job_id !== jobId) throw new Error('The CircleCI build is not the linked job.');
  return { number, build };
}

function verifyCircleBuild(build, sha, owner, repo) {
  if (build.status !== 'success' || build.branch !== 'master' || build.vcs_revision !== sha ||
      build.username !== owner || build.reponame !== repo || build.pull_requests?.length) {
    throw new Error('CircleCI did not successfully validate this exact master commit.');
  }
}

module.exports = { versionFromDistance, circleBuildLocator, fetchCircleBuild, verifyCircleBuild };
