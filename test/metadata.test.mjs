import test from 'node:test';
import assert from 'node:assert/strict';
import { resolveTrack } from '../src/metadata.mjs';
import { PlaybackTracker, buildActivity } from '../src/player.mjs';

const old = { trackId: '1', title: 'Old song', artist: 'Old artist', position: 31, duration: 120 };
const first = { key: 'track-1', id: '1', name: 'Old song', artists: [{ name: 'Old artist' }], duration: 120000, cover_url: 'https://example.com/old.jpg' };
const second = { key: 'track-2', id: '2', name: 'New song', artists: [{ name: 'New artist' }, { name: 'Guest' }], duration: 180000, cover_url: 'https://example.com/new.jpg' };
const audio = { available: true, active: true, matchedSessions: 1, meteredSessions: 1, peak: 0.2, appStartedAt: 10000 };
const queue = (key, savedAt = 20000) => ({ feed: { version: 2, savedAt, lastPlayedKey: key, playables: [first, second] } });

test('a queue switch replaces title, artist and cover even when accessibility remains on the previous song', () => {
  const tracker = new PlaybackTracker();
  const initial = resolveTrack(old, queue('track-1'), audio, 22000);
  assert.equal(initial.title, 'Old song');
  assert.equal(initial.timelineKnown, true);
  tracker.update(initial, 22000, audio);
  const next = resolveTrack(old, queue('track-2', 24000), audio, 25000);
  assert.equal(next.trackId, '2');
  assert.equal(next.title, 'New song');
  assert.equal(next.artist, 'New artist, Guest');
  assert.equal(next.coverUrl, 'https://example.com/new.jpg');
  assert.equal(next.timelineKnown, true);
  assert.equal(next.timelineEstimated, true);
  const activity = buildActivity(tracker.update(next, 25000, audio), 2, 25000);
  assert.equal(activity.details, 'New song');
  assert.equal(activity.state, 'New artist, Guest');
  assert.equal(activity.assets.large_image, 'https://example.com/new.jpg');
  assert.deepEqual(activity.timestamps, { start: 24, end: 204 });
  assert.equal(activity.timestamps.end - activity.timestamps.start, 180);
  const refreshed = resolveTrack({ ...old, trackId: '2', position: 4, duration: 180 }, queue('track-2', 24000), audio, 26000);
  assert.equal(refreshed.timelineKnown, true);
  assert.equal(refreshed.timelineEstimated, false);
  assert.equal(refreshed.position, 4);
});

test('an estimated progress bar advances only during playback and follows a fresh player time when available', () => {
  const tracker = new PlaybackTracker();
  const cache = queue('track-2', 20000);
  const sample = (time, active = true) => tracker.update(resolveTrack(old, cache, audio, time), time, { ...audio, active });
  assert.equal(sample(25000).position, 5);
  assert.equal(sample(27000).position, 7);
  assert.equal(sample(29000, false).playing, false);
  assert.equal(sample(35000, false).position, 9);
  assert.equal(sample(37000).position, 9);
  assert.equal(sample(39000).position, 11);
  const live = resolveTrack({ ...old, trackId: '2', position: 45, duration: 180 }, cache, audio, 41000);
  assert.equal(tracker.update(live, 41000, audio).position, 45);
});

test('previous app sessions do not replace live metadata; incomplete transitions clear rather than keep the previous song', () => {
  assert.equal(resolveTrack(old, queue('track-2', 1000), audio, 25000).trackId, '1');
  assert.equal(resolveTrack(old, queue('missing'), audio, 25000), null);
  assert.equal(resolveTrack(null, queue('track-2'), audio, 25000).trackId, '2');
  assert.equal(resolveTrack(null, queue('track-2'), { ...audio, appStartedAt: 0 }, 25000), null);
  const current = resolveTrack(null, queue('track-2'), { ...audio, active: false }, 25000);
  assert.equal(buildActivity(new PlaybackTracker().update(current, 25000, { ...audio, active: false })), null);
});

test('the most recently saved queue identifies a switch between feed and playlist', () => {
  const cache = { ...queue('track-1'), playlist: { ...queue('track-2', 23000).feed } };
  assert.equal(resolveTrack(old, cache, audio, 25000).trackId, '2');
});
