using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.UI;

public sealed partial class CardDefenseGame
{
    private const string BestScoreKey = "ThrowACard.BestScore";
    private Text finalBestScoreText;
    private int bestScore;
    private bool bestScoreNeedsSave;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")] private static extern int ThrowACard_LoadBestScore();
    [DllImport("__Internal")] private static extern int ThrowACard_StoreBestScore(int score);
#endif

    private void LoadBestScore()
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        bestScore = ThrowACard_LoadBestScore();
#else
        bestScore = Mathf.Max(0, PlayerPrefs.GetInt(BestScoreKey));
#endif
    }

    private void UpdateBestScore()
    {
        if (score <= bestScore) return;
#if UNITY_WEBGL && !UNITY_EDITOR
        bestScore = ThrowACard_StoreBestScore(score);
#else
        bestScore = score;
        PlayerPrefs.SetInt(BestScoreKey, score);
        bestScoreNeedsSave = true;
#endif
    }

    private void SaveBestScore()
    {
        if (!bestScoreNeedsSave) return;
        PlayerPrefs.Save();
        bestScoreNeedsSave = false;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused) return;
        UpdateBestScore();
        SaveBestScore();
    }

    private void OnApplicationPause(bool paused)
    {
        if (!paused) return;
        UpdateBestScore();
        SaveBestScore();
    }
}
