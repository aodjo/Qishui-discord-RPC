import { cachedCoverUrl, coverUrl } from './player.mjs';

// Qishui's queueItem writes lastPlayedKey through trySaveCache('save_playing')
// on a track switch, even when its renderer stops refreshing accessibility text.
// This is a source of track identity, never a source of playing/paused state.
export function resolveTrack(liveTrack, cache, audio, now = Date.now()) {
  const startedAt = audio?.appStartedAt;
  const entries = startedAt > 0 ? Object.values(cache ?? {})
    .filter(entry => entry?.version === 2 && Number.isFinite(entry.savedAt)
      && entry.savedAt >= startedAt - 2000 && entry.savedAt <= now + 5000)
    .sort((a, b) => b.savedAt - a.savedAt) : [];
  if (!entries.length) {
    if (!liveTrack) return null;
    const image = cachedCoverUrl(liveTrack.trackId, cache ?? {});
    return { ...liveTrack, ...(image ? { coverUrl: image } : {}), metadataSource: 'accessibility' };
  }
  const entry = entries[0];
  const playable = entry.playables?.find(item => item.key === entry.lastPlayedKey);
  if (!playable?.id || !playable.name) return null;
  const sameTrack = liveTrack?.trackId === playable.id;
  const duration = sameTrack && liveTrack.duration > 0 ? liveTrack.duration : Math.floor((playable.duration ?? 0) / 1000);
  if (!(duration > 0)) return null;
  const artist = [...new Set((playable.artists ?? []).map(item => item.name?.trim()).filter(Boolean))].join(', ')
    || (sameTrack ? liveTrack.artist : '') || 'Unknown artist';
  const image = coverUrl(playable.cover_url);
  return {
    trackId: playable.id,
    title: playable.name,
    artist,
    duration,
    position: sameTrack ? liveTrack.position : Math.max(0, Math.min(duration - 1, Math.floor((now - entry.savedAt) / 1000))),
    timelineKnown: true,
    timelineEstimated: !sameTrack,
    ...(image ? { coverUrl: image } : {}),
    metadataSource: 'queue-cache',
  };
}
