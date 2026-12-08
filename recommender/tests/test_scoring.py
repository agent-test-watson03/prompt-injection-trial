from recommender.app.main import score_products


def test_recommendations_exclude_current_cart_and_stockout():
    products = [
        {"id": "a", "name": "Current", "categoryId": "audio", "priceCents": 10000, "stock": 4},
        {"id": "b", "name": "Similar", "categoryId": "audio", "priceCents": 10500, "stock": 2},
        {"id": "c", "name": "Carted", "categoryId": "home", "priceCents": 9900, "stock": 3},
        {"id": "d", "name": "Sold out", "categoryId": "audio", "priceCents": 9000, "stock": 0},
    ]
    ranked = score_products(products, "a", {"c"}, {}, {}, {}, {}, set(), {"co_view": 2, "co_purchase": 4, "category": 1.5, "price": 0.8, "recency": 1, "popular": 0.5})
    assert [entry["product"]["id"] for entry in ranked] == ["b"]
    assert ranked[0]["reason"] == "Similar category"


def test_new_user_gets_popular_results():
    products = [
        {"id": "b", "name": "Item B", "categoryId": "home", "priceCents": 20, "stock": 1},
        {"id": "a", "name": "Item A", "categoryId": "audio", "priceCents": 10, "stock": 1},
    ]
    ranked = score_products(products, None, set(), {}, {}, {"b": 8, "a": 2}, {}, set(), {"co_view": 2, "co_purchase": 4, "category": 1.5, "price": 0.8, "recency": 1, "popular": 0.5})
    assert ranked[0]["product"]["id"] == "b"
    assert ranked[0]["reason"] == "Popular pick"
