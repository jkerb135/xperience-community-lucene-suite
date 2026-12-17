// A test loads a second copy of a module by giving its URL a query; the compiler finds no file for such a URL, so the copies are untyped.
declare module "*?first-copy";
declare module "*?second-copy";
declare module "*?hit-click";
declare module "*?submit-on-change-first";
declare module "*?submit-on-change-second";
