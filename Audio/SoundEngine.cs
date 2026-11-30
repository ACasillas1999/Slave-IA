using System;
using System.Windows.Media;

namespace LatigoCursor.Audio;

/// <summary>
/// Low-latency pooled audio player supporting overlapping whip crack sounds and real-time volume control.
/// </summary>
public sealed class SoundEngine : IDisposable
{
    private readonly MediaPlayer[] _players;
    private readonly Uri[] _soundUris;
    private int _nextPlayerIndex;
    private readonly Random _rng = new();
    private double _volume = 0.85;

    public double Volume
    {
        get => _volume;
        set
        {
            _volume = Math.Clamp(value, 0.0, 1.0);
            foreach (var p in _players)
            {
                p.Volume = _volume;
            }
        }
    }

    public SoundEngine(string[] wavPaths)
    {
        _soundUris = new Uri[wavPaths.Length];
        for (int i = 0; i < wavPaths.Length; i++)
        {
            _soundUris[i] = new Uri(wavPaths[i], UriKind.Absolute);
        }

        _players = new MediaPlayer[5];
        for (int i = 0; i < _players.Length; i++)
        {
            _players[i] = new MediaPlayer
            {
                Volume = _volume
            };
        }
    }

    /// <summary>
    /// Must be called on the WPF UI thread.
    /// </summary>
    public void PlayWhipCrack()
    {
        if (_soundUris.Length == 0 || _volume <= 0.001)
            return;

        var player = _players[_nextPlayerIndex];
        _nextPlayerIndex = (_nextPlayerIndex + 1) % _players.Length;

        var uri = _soundUris[_rng.Next(_soundUris.Length)];
        player.Stop();
        player.Open(uri);
        player.Volume = _volume;
        player.Position = TimeSpan.Zero;
        player.Play();
    }

    public void Dispose()
    {
        foreach (var p in _players)
        {
            try
            {
                p.Stop();
                p.Close();
            }
            catch
            {
                // Ignore cleanup exceptions
            }
        }
    }
}

