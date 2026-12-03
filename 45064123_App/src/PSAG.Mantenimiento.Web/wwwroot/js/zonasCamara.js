// Calibración visual de cámaras (Maestros → Cámaras, script 47). Sin librerías: arrastra y estira las zonas del SVG
// que está encima del video, en coordenadas de la imagen original (viewBox), y al soltar le avisa a Blazor.
// Cada zona es un <g data-zona="mesa|rodillo|carril:N" data-forma="rect|cuadrado"> con un <rect class="cuerpo"> y un
// <rect class="tirador"> (esquina para estirar).

const activos = new WeakMap();

function puntoSvg(svg, evento) {
    const p = svg.createSVGPoint();
    p.x = evento.clientX;
    p.y = evento.clientY;
    return p.matrixTransform(svg.getScreenCTM().inverse());
}

function limitar(v, min, max) {
    return Math.max(min, Math.min(max, v));
}

export function activarArrastre(svg, dotnet) {
    if (!svg || activos.has(svg)) return;
    const vb = svg.viewBox.baseVal;
    let arrastre = null;

    const alApretar = (e) => {
        const g = e.target.closest('g[data-zona]');
        if (!g || !svg.contains(g)) return;
        const cuerpo = g.querySelector('rect.cuerpo');
        const tirador = g.querySelector('rect.tirador');
        const inicio = puntoSvg(svg, e);
        arrastre = {
            g, cuerpo, tirador,
            modo: e.target.classList.contains('tirador') ? 'estirar' : 'mover',
            forma: g.dataset.forma || 'rect',
            dx: inicio.x - cuerpo.x.baseVal.value,
            dy: inicio.y - cuerpo.y.baseVal.value,
            x: cuerpo.x.baseVal.value, y: cuerpo.y.baseVal.value,
            w: cuerpo.width.baseVal.value, h: cuerpo.height.baseVal.value
        };
        svg.setPointerCapture(e.pointerId);
        e.preventDefault();
    };

    const alMover = (e) => {
        if (!arrastre) return;
        const p = puntoSvg(svg, e);
        const a = arrastre;
        const minimo = 8;
        if (a.modo === 'mover') {
            a.x = limitar(Math.round(p.x - a.dx), 0, vb.width - a.w);
            a.y = limitar(Math.round(p.y - a.dy), 0, vb.height - a.h);
        } else if (a.forma === 'cuadrado') {
            const lado = limitar(Math.round(Math.max(p.x - a.x, p.y - a.y)), minimo, Math.min(vb.width - a.x, vb.height - a.y));
            a.w = lado; a.h = lado;
        } else {
            a.w = limitar(Math.round(p.x - a.x), minimo, vb.width - a.x);
            a.h = limitar(Math.round(p.y - a.y), minimo, vb.height - a.y);
        }
        a.cuerpo.setAttribute('x', a.x); a.cuerpo.setAttribute('y', a.y);
        a.cuerpo.setAttribute('width', a.w); a.cuerpo.setAttribute('height', a.h);
        if (a.tirador) {
            const t = a.tirador.width.baseVal.value;
            a.tirador.setAttribute('x', a.x + a.w - t); a.tirador.setAttribute('y', a.y + a.h - t);
        }
        const etiqueta = a.g.querySelector('text');
        if (etiqueta && etiqueta.dataset.ancla === 'arriba-izquierda') {
            etiqueta.setAttribute('x', a.x + Number(etiqueta.dataset.margen || 0));
            etiqueta.setAttribute('y', a.y + Number(etiqueta.dataset.alto || 0));
        }
    };

    const alSoltar = (e) => {
        if (!arrastre) return;
        const a = arrastre;
        arrastre = null;
        try { svg.releasePointerCapture(e.pointerId); } catch { /* ya liberado */ }
        dotnet.invokeMethodAsync('ZonaMovida', a.g.dataset.zona, a.x, a.y, a.w, a.h);
    };

    svg.addEventListener('pointerdown', alApretar);
    svg.addEventListener('pointermove', alMover);
    svg.addEventListener('pointerup', alSoltar);
    svg.addEventListener('pointercancel', alSoltar);
    activos.set(svg, () => {
        svg.removeEventListener('pointerdown', alApretar);
        svg.removeEventListener('pointermove', alMover);
        svg.removeEventListener('pointerup', alSoltar);
        svg.removeEventListener('pointercancel', alSoltar);
    });
}

export function desactivarArrastre(svg) {
    const quitar = svg && activos.get(svg);
    if (quitar) {
        quitar();
        activos.delete(svg);
    }
}

// El video llega por la API con sesión (no se puede poner la URL en <video src>): se arma una URL local del navegador.
export function crearUrlVideo(bytes) {
    return URL.createObjectURL(new Blob([bytes], { type: 'video/mp4' }));
}

// Foto en vivo (JPEG) de la API, igual que el video.
export function crearUrlImagen(bytes) {
    return URL.createObjectURL(new Blob([bytes], { type: 'image/jpeg' }));
}

export function liberarUrl(url) {
    if (url) URL.revokeObjectURL(url);
}
