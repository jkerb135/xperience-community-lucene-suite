"""Free-license Unsplash photos used by the seed content: key -> (photo id, photographer, profile handle, alt text).

Alt texts describe what each photo shows, which is not always the exact product it illustrates.
"""

PHOTOS = {
    # Categories
    "cat-turning-tools": ("photo-1761544775659-aaa6fa2e5b3d", "Minh Đức", "meanduck", "Woodworking tools arranged on a dark workshop wall"),
    "cat-chucks": ("photo-1644358687953-b406b9ca9dda", "Mick Haupt", "rocinante_11", "A woodworking machine on a workshop table"),
    "cat-lathes": ("photo-1784896680725-21a4931852a2", "Dhiemas Afif Febriyan", "afebriyan", "A man working at a wood lathe in a cluttered workshop"),
    "cat-blanks": ("photo-1644358687651-464c503972fe", "Mick Haupt", "rocinante_11", "Wood blocks stacked on top of each other"),
    "cat-sharpening": ("photo-1537118926940-1f2ca923c46b", "Luke Schobert", "luke_schobert", "A person sharpening at a bench grinder"),
    "cat-finishes": ("photo-1675767443637-f35f2653b17a", "Brett Jordan", "brett_jordan", "Close-up of an oiled wooden board"),
    # Products
    "bowl-gouge": ("photo-1790934417501-ca8de81c9a04", "Javier Balseiro", "javier_balseiro", "A turning tool shaping wood on a lathe"),
    "skew-chisel": ("photo-1497219055242-93359eeed651", "Dominik Scythe", "drscythe", "A chisel paring curved wood"),
    "carbide-tools": ("photo-1645205441056-895632a8f5d9", "Nauval Hilmi", "nauvalhil", "A set of turned wooden bowls and plates"),
    "parting-tool": ("photo-1497218770144-3fea6dbc33fe", "Dominik Scythe", "drscythe", "Hand tools on a wooden table"),
    "scroll-chuck": ("photo-1748167535119-572c4a082205", "Maria Baranova", "maria0701", "Wood held on a lathe while it is shaped"),
    "cole-jaws": ("photo-1628281328519-485715de3bd1", "Bryan Natanael", "bryannatanael", "A round wooden bowl on gray cloth"),
    "faceplate": ("photo-1703319953390-2fb17801cbce", "William Warby", "wwarby", "A turner working a piece of wood on a lathe"),
    "pen-mandrel": ("photo-1634442490908-dc90210c8bce", "Ervan M Wirawan", "ervan_me", "Two pens in a wooden box"),
    "midi-lathe": ("photo-1745571479643-1d51369b4cb6", "Maxim Tolchinskiy", "shaikhulud", "A craftsman shaping wood on a lathe"),
    "floor-lathe": ("photo-1722411927625-0e478acf502b", "Austin", "austin_7792", "A man working on a piece of wood in a workshop"),
    "steady-rest": ("photo-1761651826130-f7099ea0c981", "Pict4life", "pict4life", "Close-up of a turned and carved furniture leg"),
    "tool-rest": ("photo-1788296817269-8df0458ab799", "HENG YIN", "maple_yin", "Wooden tools on a workbench in a sunlit workshop"),
    "maple-blank": ("photo-1611072337226-1140ab367200", "simon", "simon_berger", "Light wood plank texture"),
    "walnut-blank": ("photo-1621295693450-080546d2ec8e", "Rachel Kelli", "rachelkelli", "Dark brown wood grain with checks"),
    "olive-pen-blanks": ("photo-1590635022668-81cc8696a19d", "Marissa Daeger", "marissadaeger", "Small wooden blocks on a white table"),
    "maple-burl": ("photo-1762663983243-5d8c491dbb2b", "Reza Amiri", "reza_amiri", "A tree with a large burl in a forest"),
    "cbn-wheel": ("photo-1611021061271-d13576f6bc34", "Austin Ramsey", "austin__ramsey", "A hand holding a metal tool over wood"),
    "grinding-jig": ("photo-1426927308491-6380b6a9936f", "Barn Images", "barnimages", "Hand tools in a tool rack"),
    "diamond-hone": ("photo-1761544775976-0c81b00e81d3", "Minh Đức", "meanduck", "Woodworking tools hanging on a dark wall"),
    "grinder-platform": ("photo-1779031242599-834f49bd1c2a", "Minh Đức", "meanduck", "Woodworking tools and drawings on a workshop wall"),
    "sanding-discs": ("photo-1561297331-a9c00b9c2c44", "Paul Trienekens", "paultrienekens", "A power sander on a wooden surface"),
    "friction-polish": ("photo-1637725736802-f95edc89b4ac", "Skyler H", "skyler029", "A fountain pen on brown cloth"),
    "walnut-oil": ("photo-1590518563786-901882bf6f82", "Dhruv Saran Mehra", "dhruvsaranmehra", "A glass jar of amber liquid"),
    "paste-wax": ("photo-1688274165311-15de2165d686", "Ted Balmer", "midkiffaries", "Close-up of polished wood grain"),
    # Journal
    "art-first-bowl": ("photo-1609688538023-2090aa8e874e", "Max Letek", "blackprojection", "A round wooden bowl on a white table"),
    "art-skew": ("photo-1704026437826-7a316f21494d", "William Warby", "wwarby", "A turner working a piece of wood"),
    "art-pen": ("photo-1748167534958-e55fa778fc7c", "Maria Baranova", "maria0701", "A woodworker using a lathe"),
    "art-sharpening": ("photo-1788296827388-567d5b582406", "HENG YIN", "maple_yin", "Wooden components on a workbench in a sunlit workshop"),
    "art-hollow-form": ("photo-1628245612384-6d8bf598a2e4", "Bryan Natanael", "bryannatanael", "A round turned wooden form on a white table"),
    "art-lathe": ("photo-1748167535260-9e475106e726", "Maria Baranova", "maria0701", "Woodturning in action"),
    "art-green-wood": ("photo-1583095117095-adaeabc401ab", "Etienne Girardet", "etiennegirardet", "A stack of freshly cut logs"),
    "art-box": ("photo-1770816307472-945144576a1f", "Tim Schmidbauer", "timschmidbauer", "A wooden box with its lid open"),
    "art-sanding": ("photo-1631396326838-de37e5f8bcbc", "Bailey Alexander", "baileyal3xander", "A man finishing a piece of wood"),
    "art-finishes": ("photo-1651589822716-2bb531112b8a", "Collab Media", "collab_media", "Hands holding a wooden bowl"),
    "art-burl": ("photo-1765120827286-5bf71b7c50e0", "Tadeusz Zachwieja", "haiku_ted", "Wooden bowls showing natural grain"),
    "art-carbide": ("photo-1470342495351-a5f90c5011cd", "Clem Onojeghuo", "clemono", "Sawdust on a wooden plank"),
}
