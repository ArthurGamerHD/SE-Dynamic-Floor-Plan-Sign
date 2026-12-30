"""The demo's signs. Sizes are in metres, width x height, seen from the front."""
import math

LARGE = 2.5
SMALL = 0.5
# Neighbouring blocks' faces would share a plane with a sign that fills its cells exactly.
MARGIN = 0.005
# The triangle's corners are arcs of this radius at the model's edge, the same centres further in.
TRIANGLE_RADIUS = 0.12


def triangle_height(width):
    """The height an equilateral triangle with rounded corners has at this width."""
    return (width - 2 * (MARGIN + TRIANGLE_RADIUS)) * math.sqrt(3) / 2 + 2 * (MARGIN + TRIANGLE_RADIUS)


def triangle_corners(sign):
    """The centres of the corners' arcs, from the sign's centre, y up: bottom right, top, bottom left."""
    x, y = sign.width / 2 - MARGIN - TRIANGLE_RADIUS, sign.height / 2 - MARGIN - TRIANGLE_RADIUS
    return [(x, -y), (0.0, y), (-x, -y)]


class Sign:
    def __init__(self, key, cells, size, label, shape="rect", small=False):
        self.key = key + "Small" if small else key
        # The sign whose texture and icon this one has.
        self.art = key
        self.cells = cells
        self.width, self.height = size
        self.label = label
        # "rect", "diamond" (a square standing on its corner), "octagon", "circle" or "triangle" (on a side,
        # rounded corners): width and height are its bounds.
        self.shape = shape
        self.subtype = ("SmallDynamicSign" if small else "DynamicSign") + key
        self.model = "DynamicSign_" + self.key
        # How far the plate comes in from the large block's side to the small one's.
        self.inward = (LARGE - SMALL) / 2 if small else 0.0
        self.material = "DynamicSign_" + key


SIGNS = [
    Sign("5x3", (5, 3), (5 * LARGE, 3 * LARGE), "Sign 5x3"),
    Sign("3x3", (3, 3), (3 * LARGE, 3 * LARGE), "Sign 3x3"),
    Sign("2x3", (2, 3), (2 * LARGE, 3 * LARGE), "Sign 2x3"),
    Sign("2x2", (2, 2), (2 * LARGE, 2 * LARGE), "Sign 2x2"),
    # The vanilla Text Panel's face (LargeTextPanel: 2.5 x 1.5 m).
    Sign("Panel", (1, 1), (LARGE, 1.5), "Sign Panel"),
    Sign("Diamond", (1, 1), (LARGE, LARGE), "Sign Diamond", "diamond"),
    Sign("Octagon", (1, 1), (LARGE, LARGE), "Stop Sign", "octagon"),
    Sign("Circle", (1, 1), (LARGE, LARGE), "Sign Circle", "circle"),
    Sign("Triangle", (1, 1), (LARGE, triangle_height(LARGE)), "Sign Triangle", "triangle"),
]
# The one-block signs again for small grids, at the same size.
SMALL_SIGNS = [Sign(s.key, (5, 3 if s.key == "Panel" else 5), (s.width, s.height), s.label, s.shape, small=True)
               for s in SIGNS if s.cells == (1, 1)]
