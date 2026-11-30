const clockPattern = /^(\d{1,3}:\d{2}(?::\d{2})?)\s*\/\s*(\d{1,3}:\d{2}(?::\d{2})?)$/;
const seconds = text => text.split(':').reduce((sum, value) => sum * 60 + Number(value), 0);

function within(nodes, index, root) {
  for (let i = index, guard = 0; i >= 0 && guard < 50; i = nodes[i]?.parent ?? -1, guard++) {
    if (i === root) return true;
  }
  return false;
}

export function parsePlayer(snapshot) {
  const nodes = snapshot.nodes ?? [];
  const timerIndex = nodes.findLastIndex(n => n.role === 41 && clockPattern.test(n.name));
  if (timerIndex < 0) return null;
  const [, position, duration] = nodes[timerIndex].name.match(clockPattern);
  // The footer has both the duration indicator and quality/effects controls.
  let footer = -1;
  for (let i = nodes[timerIndex].parent; i >= 0; i = nodes[i]?.parent ?? -1) {
    if (nodes.some((n, j) => /^(音质|音效|极高|无损|标准|臻品|空间|Hi-Res)$/.test(n.name) && within(nodes, j, i))) {
      footer = i;
      break;
    }
  }
  if (footer < 0) return null;
  const artists = nodes.map((n, i) => ({ ...n, index: i }))
    .filter(n => n.role === 30 && /^#\/artist\//.test(n.value) && n.name.trim());
  const footerArtists = artists.filter(n => within(nodes, n.index, footer));
  // In the full-screen player the title and artists are above the footer.
  // Require a single track group to avoid treating background list rows as playing.
  let candidates = footerArtists;
  if (!candidates.length) {
    candidates = artists.filter(n => n.index < footer);
    const groups = new Set(candidates.map(n => {
      try { return JSON.parse(new URLSearchParams(n.value.split('?')[1]).get('et_params'))?.from_group_id; }
      catch { return undefined; }
    }).filter(Boolean));
    if (groups.size !== 1) return null;
  }
  const artist = candidates[0];
  if (!artist) return null;
  let title = '';
  for (let i = nodes[artist.index].parent, guard = 0; i >= 0 && guard < 6; i = nodes[i]?.parent ?? -1, guard++) {
    const titles = nodes.slice(0, artist.index).map((n, index) => ({ ...n, index }))
      .filter(n => n.role === 41 && n.name.trim() && within(nodes, n.index, i));
    // Membership badges such as VIP can follow the title as sibling text.
    if (titles.length) { title = titles[0].name.trim(); break; }
  }
  if (!title || !seconds(duration)) return null;
  let trackId = '';
  try {
    const params = JSON.parse(new URLSearchParams(artist.value.split('?')[1]).get('et_params'));
    if (/^\d+$/.test(params?.from_group_id)) trackId = params.from_group_id;
  } catch { /* Metadata from accessibility remains sufficient. */ }
  return {
    title,
    artist: [...new Set(candidates.filter(n => n.parent === artist.parent).map(n => n.name.trim()))].join(', ') || artist.name,
    trackId,
    position: seconds(position),
    duration: seconds(duration),
  };
}

export function isQishuiMedia(media) {
  return media?.available === true && /SodaMusic|Qishui|汽水音乐/i.test(media.sourceAppId ?? '')
    && Number.isInteger(media.playbackStatus) && media.playbackStatus >= 0 && media.playbackStatus <= 5;
}

export class PlaybackTracker {
  constructor(graceSeconds = 6) { this.graceMs = graceSeconds * 1000; }
  update(track, now = Date.now(), audio = null, media = null) {
    if (!track) { this.last = null; this.changedAt = 0; this.playing = false; return null; }
    const key = `${track.title}\0${track.artist}\0${track.trackId}`;
    const sameTrack = this.last?.key === key;
    const wasPlaying = sameTrack && this.playing;
    const mediaKnown = isQishuiMedia(media);
    const audioKnown = audio?.available === true && (audio.matchedSessions > 0 || !audio.error);
    const meterKnown = Number.isFinite(audio?.peak)
      && (audio.meteredSessions > 0 || audio.meteredSessions === undefined);
    let position = track.position;
    if (!mediaKnown && sameTrack && (track.timelineEstimated || (audioKnown && track.position === this.last.position))) {
      // An occluded Chromium window may stop updating its text while audio
      // continues. Advance from the last sample instead of freezing the timer.
      position = this.position + (wasPlaying ? Math.max(0, now - this.sampledAt) / 1000 : 0);
    }
    if (!sameTrack) { this.playing = false; this.changedAt = now; this.lastSoundAt = null; }
    if (mediaKnown) {
      // An explicit paused/stopped signal takes effect in this sample; no
      // silence debounce and no reliance on the renderer or audio stream state.
      this.playing = media.playbackStatus === 4;
    } else if (audioKnown && !audio.active) {
      this.playing = false;
      this.lastSoundAt = null;
    } else if (audioKnown && meterKnown) {
      // Qishui keeps a silent stream active after pause. Session activity alone
      // cannot establish playback; retain short quiet gaps, then clear presence.
      if (audio.peak > 0.00001) {
        this.lastSoundAt = now;
        this.playing = true;
      } else {
        this.playing = Boolean(wasPlaying && this.lastSoundAt !== null && now - this.lastSoundAt < this.graceMs);
      }
    // Fall back to the visible clock if audio or its peak meter is unavailable.
    } else if (sameTrack && track.position > this.last.position && track.position - this.last.position <= 5) {
      this.changedAt = now;
      this.playing = true;
    } else if (now - this.changedAt >= this.graceMs) {
      this.playing = false;
    }
    this.position = Math.max(0, Math.min(position, track.duration));
    this.sampledAt = now;
    this.last = { key, position: track.position };
    return { ...track, position: Math.floor(this.position), playing: this.playing, playbackSource: mediaKnown ? 'windows-media' : audioKnown && (!audio.active || meterKnown) ? 'audio-session' : 'visible-clock' };
  }
}

function discordText(text) {
  // Discord requires at least two characters for details and state.
  const value = [...text].slice(0, 128).join('');
  return [...value].length === 1 ? `${value}\u200b` : value;
}

export function buildActivity(track, type = 2, now = Date.now()) {
  if (!track?.playing) return null;
  const start = Math.floor(now / 1000) - track.position;
  const activity = {
    type,
    name: '汽水音乐',
    status_display_type: 0,
    details: discordText(track.title),
    state: discordText(track.artist),
    instance: false,
  };
  if (track.timelineKnown !== false) activity.timestamps = { start, end: start + track.duration };
  if (track.coverUrl && /^https:\/\//.test(track.coverUrl)) {
    activity.assets = { large_image: track.coverUrl };
  }
  return activity;
}

export function coverUrl(info) {
  if (typeof info === 'string') return /^https:\/\//.test(info) ? info : '';
  const base = info?.urls?.[0];
  if (typeof base !== 'string' || !/^https:\/\//.test(base)) return '';
  if (!info.uri) return base;
  const suffix = info.template_prefix ? `${info.template_prefix}-crop-center:400:400.jpg` : 'c5_400x400.jpg';
  return `${base}${info.uri}~${suffix}`;
}

export function cachedCoverUrl(trackId, cache) {
  if (!trackId) return '';
  for (const entry of Object.values(cache)) {
    // IDs remain stable when the visible title contains badges or other labels.
    const item = entry?.playables?.find(p => p.id === trackId);
    const url = coverUrl(item?.cover_url);
    if (url) return url;
  }
  return '';
}
