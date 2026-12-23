// View models share a few things that are one-per-process by design: the messenger that announces
// changed data, the current language, and the date and category the entry dialog remembers from
// the entry before. Tests running side by side would hear each other through them, so they run one
// after another. (The Core tests are another assembly, and still run in parallel.)
[assembly: CollectionBehavior(DisableTestParallelization = true)]
