using UnityEngine;
using System.Collections;

public class PreGameHandler : MonoBehaviour
{

    [SerializeField] private RectTransform fill;
    [SerializeField] private float maxFillWidth = 420f;
    [SerializeField] private GameObject loadingBarPanel;

    public void SetProgress(float progress)
    {
        progress = Mathf.Clamp01(progress);

        fill.sizeDelta = new Vector2(
            maxFillWidth * progress,
            fill.sizeDelta.y
        );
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