import test from 'node:test';
import assert from 'node:assert/strict';
import { parsePlayer, PlaybackTracker, buildActivity, coverUrl, cachedCoverUrl } from '../src/player.mjs';
import { encodeFrame, FrameDecoder } from '../src/rpc.mjs';

function fixture({ footerTrack = false, ambiguous = false, badge = '' } = {}) {
  const nodes = [];
  const add = (parent, role = 20, name = '', value = '') => nodes.push({ parent, role, name, value }) - 1;
  const root = add(-1);
  const group = add(root);
  if (ambiguous) {
    const row = add(group);
    add(row, 41, 'Other song');
    add(row, 30, 'Other artist', '#/artist/9?et_params=' + encodeURIComponent(JSON.stringify({ from_group_id: '999' })));
  }
  const info = add(group);
  add(info, 41, '中文 노래');
  if (badge) add(info, 41, badge);
  const artists = add(info);
  add(artists, 30, '歌手', '#/artist/123?et_params=' + encodeURIComponent(JSON.stringify({ from_group_id: '456' })));
  const footer = footerTrack ? group : add(root);
  add(footer, 41, '01:12 / 03:30');
  add(footer, 41, '音质');
  return { nodes };
}

test('reads the full player and the compact footer without collecting background titles', () => {
  for (const footerTrack of [false, true]) {
    assert.deepEqual(parsePlayer(fixture({ footerTrack })), {
      title: '中文 노래', artist: '歌手', trackId: '456', position: 72, duration: 210,
    });
  }
  assert.equal(parsePlayer(fixture({ ambiguous: true })), null);
  assert.equal(parsePlayer({ nodes: [] }), null);
});

test('only advancing time starts activity; pauses, missing windows and seeks clear it', () => {
  const tracker = new PlaybackTracker(6);
  const song = { title: 'Song', artist: 'Artist', position: 0, duration: 120 };
  assert.equal(tracker.update(song, 0).playing, false);
  assert.equal(tracker.update({ ...song, position: 2 }, 2000).playing, true);
  assert.equal(tracker.update({ ...song, position: 2 }, 6000).playing, true);
  assert.equal(tracker.update({ ...song, position: 2 }, 8000).playing, false);
  assert.equal(tracker.update({ ...song, position: 90 }, 10000).playing, false);
  assert.equal(tracker.update({ ...song, position: 92 }, 12000).playing, true);
  assert.equal(tracker.update({ ...song, title: 'Next', position: 0 }, 14000).playing, false);
  assert.equal(tracker.update(null, 16000), null);
  assert.equal(tracker.update({ ...song, position: 95 }, 18000).playing, false);
});

test('music activity includes listening type and accurately offset progress timestamps', () => {
  const track = { title: '曲', artist: '人', position: 30, duration: 120, playing: true };
  const activity = buildActivity(track, 2, 1_000_000);
  assert.equal(activity.type, 2);
  assert.equal(activity.name, '汽水音乐');
  assert.equal(activity.state, track.artist + '\u200b');
  assert.equal(activity.status_display_type, 0);
  assert.deepEqual(activity.timestamps, { start: 970, end: 1090 });
  assert.equal(activity.details, '曲\u200b');
  assert.equal(buildActivity({ ...track, playing: false }), null);
  assert.equal(buildActivity(track, 0).type, 0);
});

test('active Qishui audio keeps activity visible when its background window clock freezes', () => {
  const tracker = new PlaybackTracker(6);
  const track = { title: 'Song', artist: 'Artist', trackId: '123', position: 31, duration: 222 };
  const audio = { available: true, active: true, matchedSessions: 2, peak: 0.2 };
  assert.equal(tracker.update(track, 0, audio).playing, true);
  const background = tracker.update(track, 12000, audio);
  assert.equal(background.playing, true);
  assert.equal(background.position, 43);
  assert.equal(background.playbackSource, 'audio-session');
  assert.ok(buildActivity(background));
  const paused = tracker.update(track, 14000, { ...audio, active: false, peak: 0 });
  assert.equal(paused.playing, false);
  assert.equal(buildActivity(paused), null);
  assert.equal(tracker.update(track, 20000, { ...audio, active: false }).position, 45);
  assert.equal(tracker.update(track, 22000, audio).position, 45);
  assert.equal(tracker.update(track, 24000, audio).position, 47);
  const refreshed = tracker.update({ ...track, position: 90 }, 26000, audio);
  assert.equal(refreshed.position, 90);
  assert.equal(tracker.update(track, 28000, { available: true, active: false, matchedSessions: 0 }).playing, false);
});

test('constructs artwork URLs from Qishui cached image descriptors', () => {
  assert.equal(coverUrl({ urls: ['https://example.com/img/'], uri: 'cover', template_prefix: 'tplv-cover' }),
    'https://example.com/img/cover~tplv-cover-crop-center:400:400.jpg');
  assert.equal(coverUrl('http://example.com/cover.jpg'), '');
  assert.equal(coverUrl(null), '');
});

test('pause clears an active but silent stream, while brief quiet gaps and resume are handled', () => {
  const tracker = new PlaybackTracker(6);
  const track = { title: 'Song', artist: 'Artist', trackId: '123', position: 7, duration: 180 };
  const audible = { available: true, active: true, matchedSessions: 2, meteredSessions: 2, peak: 0.2 };
  const silent = { ...audible, peak: 0 };
  assert.equal(tracker.update(track, 0, silent).playing, false);
  assert.equal(tracker.update(track, 2000, audible).playing, true);
  assert.equal(tracker.update(track, 4000, silent).playing, true);
  assert.equal(tracker.update(track, 6000, silent).playing, true);
  const paused = tracker.update(track, 8000, silent);
  assert.equal(paused.playing, false);
  assert.equal(buildActivity(paused), null);
  const position = paused.position;
  assert.equal(tracker.update(track, 12000, silent).position, position);
  assert.equal(tracker.update(track, 14000, audible).playing, true);
  assert.equal(tracker.update(track, 16000, { ...audible, peak: 0.0001 }).playing, true);
  assert.equal(tracker.update(track, 18000, { ...audible, meteredSessions: 0 }).playbackSource, 'visible-clock');
});

test('VIP labels do not replace the title or prevent the current cover from being sent', () => {
  for (const footerTrack of [false, true]) {
    const track = parsePlayer(fixture({ footerTrack, badge: 'VIP' }));
    assert.equal(track.title, '中文 노래');
    const cache = { feed: { playables: [
      { id: '999', name: 'VIP', cover_url: 'https://example.com/wrong.jpg' },
      { id: '456', name: 'Different display title', cover_url: 'https://example.com/current.jpg' },
    ] } };
    const image = cachedCoverUrl(track.trackId, cache);
    const activity = buildActivity({ ...track, coverUrl: image, playing: true });
    assert.equal(activity.assets.large_image, 'https://example.com/current.jpg');
    assert.equal(activity.assets.large_text, undefined);
    assert.equal(cachedCoverUrl('missing', cache), '');
  }
});

test('IPC decoder handles fragmented unicode frames and multiple messages in one chunk', () => {
  const first = encodeFrame(1, { details: '中文 노래 🎵' });
  const second = encodeFrame(3, { ping: true });
  const decoder = new FrameDecoder();
  assert.deepEqual(decoder.push(first.subarray(0, 6)), []);
  assert.deepEqual(decoder.push(first.subarray(6, 12)), []);
  assert.deepEqual(decoder.push(Buffer.concat([first.subarray(12), second])), [
    { opcode: 1, data: { details: '中文 노래 🎵' } }, { opcode: 3, data: { ping: true } },
  ]);
  const oversized = Buffer.alloc(8); oversized.writeUInt32LE(2 * 1024 * 1024, 4);
  assert.throws(() => new FrameDecoder().push(oversized), /too large/);
});
