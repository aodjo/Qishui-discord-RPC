import test from 'node:test';
import assert from 'node:assert/strict';
import { resolveMediaTrack, isQishuiMedia } from '../src/media.mjs';
import { PlaybackTracker, buildActivity } from '../src/player.mjs';

const media = { available: true, sourceAppId: '汽水音乐', playbackStatus: 4, title: 'Current', artist: 'Artist',
  position: 10.5, start: 0, end: 120.6, updatedAt: 10000, rate: 1 };
const audio = { available: true, active: true, matchedSessions: 2, meteredSessions: 1, peak: 0 };

test('an explicit pause clears activity in the same sample despite a running audio stream', () => {
  const tracker = new PlaybackTracker(6);
  const track = resolveMediaTrack(media, {}, 10200);
  assert.equal(tracker.update(track, 10200, audio, media).playing, true);
  const paused = { ...media, playbackStatus: 5, rate: 0, position: 10.7 };
  const result = tracker.update(resolveMediaTrack(paused, {}, 10300), 10300, { ...audio, peak: 0.5 }, paused);
  assert.equal(result.playing, false);
  assert.equal(result.playbackSource, 'windows-media');
  assert.equal(buildActivity(result), null);
  assert.equal(tracker.update(track, 10400, audio, media).playing, true);
  for (const playbackStatus of [0, 1, 2, 3, 5]) {
    assert.equal(tracker.update(track, 10500 + playbackStatus, audio, { ...media, playbackStatus }).playing, false);
  }
});

test('system metadata supplies the current cover and accurate progress without renderer updates', () => {
  const cache = { feed: { playables: [
    { id: 'old', name: 'Old song', artists: [{ name: 'Artist' }], cover_url: 'https://example.com/old.jpg' },
    { id: 'current', name: 'Current', artists: [{ name: 'Artist' }], cover_url: 'https://example.com/current.jpg' },
  ] } };
  const track = resolveMediaTrack(media, cache, 12500);
  assert.equal(track.trackId, 'current');
  assert.equal(track.position, 13);
  assert.equal(track.duration, 120);
  assert.equal(track.coverUrl, 'https://example.com/current.jpg');
  const paused = resolveMediaTrack({ ...media, playbackStatus: 5, rate: 0 }, cache, 999999);
  assert.equal(paused.position, 10.5);
  const activity = buildActivity({ ...track, playing: true }, 2, 12500);
  assert.deepEqual(activity.timestamps, { start: -1, end: 119 });
  assert.equal(activity.assets.large_text, undefined);
});

test('other applications and invalid media states cannot override Qishui playback', () => {
  for (const invalid of [{ ...media, sourceAppId: 'Brave' }, { ...media, available: false }, { ...media, playbackStatus: 99 }]) {
    assert.equal(isQishuiMedia(invalid), false);
    assert.equal(resolveMediaTrack(invalid, {}), null);
  }
  assert.equal(resolveMediaTrack({ ...media, title: '' }, {}), null);
});
