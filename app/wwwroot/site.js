// Gastpagina's: opladen, galerij en diavoorstelling
(() => {
    const part = (root, name) => root.querySelector(`[data-part="${name}"]`);

    const upload = document.getElementById("upload");
    if (upload) {
        const label = upload.querySelector("label"), input = upload.querySelector("input");
        const progress = part(upload, "progress"), done = part(upload, "done"), errors = part(upload, "errors");
        const list = errors.querySelector("ul"), text = upload.dataset;
        let busy = false;

        const send = async file => {
            if (file.size > text.max) return text.tooLarge;
            const body = new FormData();
            body.append("file", file);
            try {
                const { ok, status } = await fetch(text.url, { method: "POST", body });
                return ok ? null : { 403: text.closed, 409: text.full, 413: text.tooLarge, 415: text.badType }[status] ?? text.error;
            } catch {
                return text.error;
            }
        };

        const start = async files => {
            if (busy || !files.length) return;
            busy = true;
            let uploaded = 0;
            list.replaceChildren();
            errors.hidden = true;
            progress.hidden = false;
            const show = percent => {
                part(progress, "percent").textContent = `${percent}%`;
                progress.querySelector("progress").value = percent;
            };
            show(0);
            for (const [i, file] of files.entries()) {
                const error = await send(file);
                if (error) {
                    const item = document.createElement("li");
                    item.textContent = `${file.name}: ${error}`;
                    list.append(item);
                    errors.hidden = false;
                } else uploaded++;
                show(Math.round((i + 1) / files.length * 100));
            }
            progress.hidden = true;
            busy = false;
            if (uploaded) {
                label.classList.add("hidden");
                done.hidden = false;
                setTimeout(() => { done.hidden = true; label.classList.remove("hidden"); }, 3000);
            }
        };

        input.addEventListener("change", () => { const files = [...input.files]; input.value = ""; start(files); });
        for (const type of ["dragenter", "dragover"]) label.addEventListener(type, e => { e.preventDefault(); label.dataset.active = ""; });
        for (const type of ["dragleave", "drop"]) label.addEventListener(type, e => { e.preventDefault(); delete label.dataset.active; });
        label.addEventListener("drop", e => start([...e.dataTransfer.files]));
        addEventListener("beforeunload", e => { if (busy) e.preventDefault(); });
    }

    const gallery = document.getElementById("gallery"), lightbox = document.getElementById("lightbox");
    if (gallery) {
        const photos = [...gallery.querySelectorAll("img")];
        let index = 0;
        const show = i => {
            index = (i + photos.length) % photos.length;
            lightbox.querySelector("img").src = photos[index].src;
            lightbox.querySelector("p").textContent = `${index + 1} / ${photos.length}`;
        };
        gallery.addEventListener("click", e => {
            const img = e.target.closest("button")?.querySelector("img");
            if (img) { show(photos.indexOf(img)); lightbox.showModal(); }
        });
        lightbox.addEventListener("click", e => {
            const go = e.target.closest("button")?.dataset.go;
            if (go === "close") lightbox.close();
            else if (go) show(index + Number(go));
        });
        lightbox.addEventListener("keydown", e => {
            if (e.key === "ArrowLeft") show(index - 1);
            if (e.key === "ArrowRight") show(index + 1);
        });
    }

    const slideshow = document.getElementById("slideshow");
    if (slideshow) {
        const photo = part(slideshow, "photo");
        let ids = [], index = -1;
        const next = () => {
            if (!ids.length) return;
            index = (index + 1) % ids.length;
            photo.src = `/photos/${ids[index]}`;
            photo.hidden = false;
            part(slideshow, "empty").hidden = true;
            part(slideshow, "counter").textContent = `${index + 1} / ${ids.length}`;
            photo.classList.remove("animate-fade-in");
            void photo.offsetWidth; // herstart de animatie
            photo.classList.add("animate-fade-in");
        };
        const refresh = async () => {
            try {
                const response = await fetch(slideshow.dataset.url);
                if (response.ok) ids = await response.json();
            } catch { /* geen verbinding: de volgende ronde opnieuw */ }
            if (index < 0) next();
        };
        refresh();
        setInterval(refresh, 30000);
        setInterval(next, 5000);
    }
})();
