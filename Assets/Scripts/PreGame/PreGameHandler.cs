using UnityEngine;
using UnityEngine.UI;
using System.Collections;

public class PreGameHandler : MonoBehaviour
{

    [Tooltip("Coloured part of the loading bar (Image Type: Filled, Horizontal). It is revealed from left to right.")]
    [SerializeField] private Image fill;
    [Tooltip("Where the bar starts and ends inside the fill picture (0 = left edge, 1 = right edge).")]
    [SerializeField] private Vector2 fillRange = new Vector2(0.045f, 0.957f);
    [SerializeField] private GameObject loadingBarPanel;

    public void SetProgress(float progress)
    {
        progress = Mathf.Clamp01(progress);

        fill.fillAmount = Mathf.Lerp(fillRange.x, fillRange.y, progress);
    }

    // Start is called once before the first execution of Update after the MonoBehaviour is created
    void Start()
    {
        StartCoroutine(FillLoadingBar());
        StartCoroutine(CarSelection());
    }

    // Update is called once per frame
    void Update()
    {
        
    }

    IEnumerator FillLoadingBar()
    {
        float duration = 3f;
        float elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;

            float progress = Mathf.Clamp01(elapsed / duration);
            SetProgress(progress);

            yield return null;
        }
        SetProgress(1f);
    }

    IEnumerator CarSelection()
    {
        yield return new WaitForSeconds(3f);
        loadingBarPanel.SetActive(false);
    }
}