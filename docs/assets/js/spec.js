/**
 * Numbers the reading column's paragraphs in the margin ([0001], linkable) and turns
 * paragraphs that hold only a screenshot into numbered figures whose caption is the image's alt text.
 * Runs once on page load; changes only the DOM of #main-content > main.
 */
document.addEventListener("DOMContentLoaded", function () {
  var main = document.querySelector("#main-content > main");
  if (!main) return;
  var n = 0, fig = 0;
  main.querySelectorAll(":scope > p:not(.developer)").forEach(function (p) {
    var only = p.children.length === 1 && p.textContent.trim() === "" ? p.firstElementChild : null;
    var img = only && only.tagName === "IMG" ? only : null;
    if (img) {
      // The caption carries the description, so the image is marked decorative to avoid reading it twice.
      fig += 1;
      var figure = document.createElement("figure");
      figure.className = "spec-figure";
      var caption = document.createElement("figcaption");
      var label = document.createElement("b");
      label.textContent = "Fig. " + fig;
      caption.append(label, document.createTextNode(img.alt));
      img.alt = "";
      figure.append(img, caption);
      p.replaceWith(figure);
      return;
    }
    n += 1;
    if (!p.id) p.id = "p-" + n;
    var a = document.createElement("a");
    a.className = "pnum";
    a.href = "#" + p.id;
    a.setAttribute("aria-hidden", "true");
    a.tabIndex = -1;
    a.textContent = "[" + String(n).padStart(4, "0") + "]";
    p.prepend(a);
  });
});
